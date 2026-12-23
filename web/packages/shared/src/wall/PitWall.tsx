import type { Ref } from 'react';
import { useCallback, useMemo, useState } from 'react';
import {
  Responsive,
  useContainerWidth,
  type Layout,
  type ResizeHandleAxis,
} from 'react-grid-layout';
import 'react-grid-layout/css/styles.css';
import { useLive } from '../live/useLive';
import { useSim } from '../sim/sim';
import {
  BREAKPOINTS,
  breakpointFor,
  CANONICAL_BREAKPOINT,
  COLUMNS,
  WALL_BREAKPOINTS,
  type WallBreakpoint,
} from './breakpoints';
import { defaultWallFor, findPanel, isDriverWidget, panelsFor } from './catalogue';
import { layoutAt, withGeometryAt } from './geometry';
import { importWall, type ImportNotice } from './importWall';
import { ResizeHandle } from './ResizeHandle';
import { COMPACTOR, useKeyboardArrange } from './useKeyboardArrange';
import { useSavedWall } from './useSavedWall';
import { downloadViewFile } from './viewFile';
import { WallTile } from './WallTile';
import { WallToolbar } from './WallToolbar';
import { WALL_VIEW_VERSION } from './wallView';

interface PitWallProps {
  capabilities: readonly string[];
  /**
   * The car every widget on this wall is about.
   *
   * One car, and required rather than nullable: the wall is only mounted once something is
   * selected, because a wall with nobody to draw is not a wall with empty tiles — it is a page that
   * should be showing the timing tower instead. See `SessionView` for the two states.
   */
  driverKey: string;
  /** How the car is named in the wall's heading. */
  displayName: (driverKey: string) => string;
}

/**
 * How tall one grid cell is, in pixels.
 *
 * A chart's minimum useful height is what set this: the smallest thing on the wall asks for two
 * rows, and a uPlot trace stops being readable below about a hundred pixels of plot area.
 */
const ROW_HEIGHT = 34;

/**
 * The tile's heading is the only thing that starts a drag.
 *
 * Without a handle every chart inside a tile swallows the gesture, and a uPlot canvas is most of a
 * tile's surface — so a whole-tile drag would feel broken everywhere it matters. Hoisted to module
 * scope so it is not a fresh object on every render, for the same reason the chart specs are.
 */
const DRAG_CONFIG = { handle: '.wall__widget-grip' } as const;

/** Enough to tell two placements of the same widget apart, which is all an instance id is for. */
function newInstanceId(): string {
  return `w${Date.now().toString(36)}${Math.random().toString(36).slice(2, 7)}`;
}

/**
 * The pit wall: the widgets the user has placed, where they placed them.
 *
 * **Nothing here renders per focus frame.** Every widget paints itself from a
 * `requestAnimationFrame` loop against the store's ring buffers. This component re-renders when the
 * layout changes — a drag, a resize, an add, a remove — and at no other time, which is why dragging
 * a tile does not compete with sixty frames a second of telemetry.
 *
 * **No widget is bound to a car.** Every tile is about whichever driver is selected, which is what
 * makes the saved arrangement portable: a wall names widgets and positions and nothing else, so the
 * same document opens against any session without a position ever resolving to the wrong car. The
 * layout is stored per simulator; see `wallView.ts` for why that is the right grain.
 */
export function PitWall({ capabilities, driverKey, displayName }: PitWallProps) {
  const { store } = useLive();
  const sim = useSim();
  const { gameKey } = sim;
  const { width, containerRef } = useContainerWidth();

  // Sorted and deduplicated: with two collectors in a room the same capability arrives twice, and
  // an unstable list would rebuild the picker on every room-list message.
  const stableCapabilities = useMemo(() => [...new Set(capabilities)].sort(), [capabilities]);

  const [widgets, setWidgets] = useSavedWall(sim, stableCapabilities);
  const [picking, setPicking] = useState(false);
  const [notice, setNotice] = useState<ImportNotice | null>(null);

  /** What the picker offers: everything this room can actually feed. */
  const addable = useMemo(
    () => panelsFor(sim, stableCapabilities).filter(isDriverWidget),
    [sim, stableCapabilities],
  );

  const available = useMemo(() => new Set(addable.map((panel) => panel.id)), [addable]);

  const addWidget = useCallback(
    (widgetId: string) => {
      const entry = findPanel(sim, widgetId);
      if (entry === null) {
        return;
      }

      setWidgets((current) => [
        ...current,
        {
          instanceId: newInstanceId(),
          widgetId,
          // Dropped at the bottom of the wall, where there is always room. Placing it in the first
          // gap would be cleverer and worse: a widget appearing somewhere in the middle of an
          // arrangement the user built is a widget they then have to go and find.
          //
          // One row past the lowest tile rather than `Number.MAX_SAFE_INTEGER`. The grid compacts
          // either to the same place, but this is a number a person reading an exported file can
          // make sense of — and the canonical arrangement is only rewritten when somebody arranges
          // at that width, so a sentinel dropped in here would stay in the file indefinitely.
          x: 0,
          y: current.reduce((lowest, widget) => Math.max(lowest, widget.y + widget.h), 0),
          w: entry.defaultSize.w,
          h: entry.defaultSize.h,
        },
      ]);
      setPicking(false);
    },
    [sim, setWidgets],
  );

  const removeWidget = useCallback(
    (instanceId: string) => {
      setWidgets((current) => current.filter((widget) => widget.instanceId !== instanceId));
    },
    [setWidgets],
  );

  /**
   * Turns one channel off, or back on, for one tile.
   *
   * Keyed by `instanceId` rather than by widget id, which is the whole point: two tyre-wear tiles
   * are two separate questions, and narrowing one to the front left must leave the other alone. It
   * is also why this lives on the widget in the saved wall rather than anywhere central — there is
   * no such thing as "the" tyre-wear chart's channels.
   */
  const toggleChannel = useCallback(
    (instanceId: string, channelId: string) => {
      setWidgets((current) =>
        current.map((widget) => {
          if (widget.instanceId !== instanceId) {
            return widget;
          }

          const hidden = widget.hiddenChannels ?? [];
          const next = hidden.includes(channelId)
            ? hidden.filter((id) => id !== channelId)
            : [...hidden, channelId];

          return { ...widget, hiddenChannels: next };
        }),
      );
    },
    [setWidgets],
  );

  const exportView = useCallback(() => {
    downloadViewFile(gameKey, { version: WALL_VIEW_VERSION, widgets });
  }, [gameKey, widgets]);

  /**
   * Back to the simulator's suggested wall.
   *
   * The wall is otherwise a one-way door: `loadWallView` deliberately tells "never arranged" from
   * "arranged empty", so clearing every tile does not bring the default back, and there is no undo.
   * That was survivable while every arrangement was reachable — and it stopped being so the moment
   * a geometry the user did not choose could put a tile somewhere its Remove button cannot be
   * clicked. Import already refuses to leave the wall in a state it cannot get out of; this is the
   * same promise for every other route in.
   *
   * Says what it did, because a wall vanishing and being replaced is a large enough change that
   * silence would read as a fault.
   */
  const resetView = useCallback(() => {
    setWidgets(defaultWallFor(sim, stableCapabilities));
    setPicking(false);
    setNotice({ tone: 'info', text: 'Back to the starting wall for this simulator.' });
  }, [sim, stableCapabilities, setWidgets]);

  const importView = useCallback(
    async (file: File) => {
      const imported = await importWall(file, sim);
      if (imported.widgets !== null) {
        setWidgets(imported.widgets);
      }

      setNotice(imported.notice);
    },
    [sim, setWidgets],
  );

  /**
   * Which monitor's arrangement is being edited.
   *
   * Derived from the measured width rather than tracked through the grid's `onBreakpointChange`,
   * so it cannot be a frame behind the layout callback that depends on it. See `breakpointFor`.
   */
  const breakpoint = breakpointFor(width);

  /**
   * Writes a drag, a resize, or a keyboard nudge back — to *this* monitor's arrangement, not to
   * every monitor's.
   *
   * Merged into the existing widgets rather than rebuilt from the layout, because the layout only
   * carries geometry — the widget id lives here and would be lost by a rebuild.
   *
   * The breakpoint is the load-bearing part. This fires for the grid's own rescaling as well as for
   * a gesture, so writing its numbers into the canonical fields meant that opening the wall on a
   * narrower screen once rewrote the arrangement for every screen, permanently. Routed through
   * `withGeometryAt`, a laptop's placements land in that breakpoint's side table and the numbers the
   * 4K wall is written in are never touched.
   *
   * Arranging by keyboard hands its layouts here too, so pointer and keyboard share one way in.
   */
  const applyLayout = useCallback(
    (layout: Layout) => {
      const geometry = new Map(layout.map((item) => [item.i, item]));

      setWidgets((current) =>
        current.map((widget) => {
          const item = geometry.get(widget.instanceId);
          if (item === undefined) {
            return widget;
          }

          return withGeometryAt(widget, breakpoint, {
            x: item.x,
            y: item.y,
            w: item.w,
            h: item.h,
          });
        }),
      );
    },
    [breakpoint, setWidgets],
  );

  const { arrangement, announcement, onKeyDown, onBlur } = useKeyboardArrange({
    sim,
    widgets,
    setWidgets,
    breakpoint,
    applyLayout,
  });

  const renderResizeHandle = useCallback(
    (axis: ResizeHandleAxis, ref: Ref<HTMLElement>) => (
      <ResizeHandle
        axis={axis}
        ref={ref}
        onKeyDown={(event, instanceId) => onKeyDown(event, instanceId, 'resize')}
        onBlur={(instanceId) => onBlur(instanceId, 'resize')}
      />
    ),
    [onKeyDown, onBlur],
  );

  /**
   * The grid's own view of the wall, one layout per breakpoint, with each widget's floor attached.
   *
   * `minW`/`minH` come off the catalogue entry, so the size below which a widget stops being worth
   * reading is set by the widget and enforced by the grid — the drag simply stops. Capped at the
   * breakpoint's column count, because a widget asking for six columns on a four-column wall would
   * otherwise be given a floor it cannot stand on. A widget whose entry has gone missing gets no
   * floor, because there is nobody left to ask — and it still has to be movable, or it cannot be
   * removed.
   *
   * Every breakpoint is stated rather than left for the grid to derive. A derived layout is handed
   * back through `onLayoutChange` and stored anyway, so the alternative is not "fewer numbers", it
   * is "the same numbers, arrived at one render later".
   */
  const layouts = useMemo(() => {
    const result: Partial<Record<WallBreakpoint, Layout>> = {};

    for (const name of WALL_BREAKPOINTS) {
      // A width nobody has arranged is deliberately left out, so the grid derives it by scaling the
      // canonical arrangement — three tiles across twelve columns become two across eight, in
      // proportion. Stating it here instead would mean clamping twelve-column numbers into eight,
      // which stacks everything into the first column and calls it a layout. The derived version is
      // handed back through `onLayoutChange` and stored, so a width becomes explicit the first time
      // it is used and is never derived again.
      if (name === CANONICAL_BREAKPOINT || widgets.some((widget) => widget.at?.[name])) {
        result[name] = layoutAt(widgets, sim, name);
      }
    }

    return result;
  }, [sim, widgets]);

  return (
    <section className="wall" aria-label="Pit wall">
      <WallToolbar
        title={displayName(driverKey)}
        picking={picking}
        isEmpty={widgets.length === 0}
        onTogglePicking={() => setPicking((open) => !open)}
        onExport={exportView}
        onImport={(file) => void importView(file)}
        onReset={resetView}
      />

      {notice !== null && (
        <div className={`banner banner--${notice.tone}`} role="status">
          <span>{notice.text}</span>
          <button type="button" className="link-button" onClick={() => setNotice(null)}>
            Dismiss
          </button>
        </div>
      )}

      {/*
        Announces entering and leaving a keyboard arrange mode. Separate from the notice banner
        above: that one is a dismissible complaint about a file with its own `role="status"`, and a
        second element carrying that role would make `getByRole('status')` ambiguous wherever both
        are on screen at once. `aria-live` alone still gets this announced without claiming the role.
      */}
      <div className="visually-hidden" aria-live="polite" aria-atomic="true">
        {announcement}
      </div>

      {picking && (
        <div className="wall__picker">
          {addable.length === 0 ? (
            <p className="wall__note">
              This session reports no channels that can be put on the wall.
            </p>
          ) : (
            addable.map((panel) => (
              <button
                key={panel.id}
                type="button"
                className="link-button wall__picker-item"
                onClick={() => addWidget(panel.id)}
              >
                {panel.title}
              </button>
            ))
          )}
        </div>
      )}

      <div ref={containerRef} className="wall__grid">
        {widgets.length === 0 && (
          <p className="wall__note">
            Nothing on the wall. Add the charts you want in front of you and they will be here next
            time.
          </p>
        )}

        <Responsive
          width={width}
          layouts={layouts}
          breakpoints={BREAKPOINTS}
          cols={COLUMNS}
          rowHeight={ROW_HEIGHT}
          onLayoutChange={applyLayout}
          dragConfig={DRAG_CONFIG}
          compactor={COMPACTOR}
          resizeConfig={{ handleComponent: renderResizeHandle }}
        >
          {widgets.map((widget) => {
            const entry = findPanel(sim, widget.widgetId);
            const title = entry?.title ?? widget.widgetId;
            const titleId = `wall-widget-title-${widget.instanceId}`;
            const arranging =
              arrangement?.instanceId === widget.instanceId ? arrangement.mode : null;

            return (
              <div
                key={widget.instanceId}
                className={
                  arranging === null ? 'wall__widget' : 'wall__widget wall__widget--arranging'
                }
                role="group"
                aria-labelledby={titleId}
                data-widget-instance-id={widget.instanceId}
              >
                <WallTile
                  widget={widget}
                  entry={entry}
                  title={title}
                  titleId={titleId}
                  isAvailable={available.has(widget.widgetId)}
                  isMoving={arranging === 'move'}
                  store={store}
                  driverKey={driverKey}
                  onMoveKeyDown={(event) => onKeyDown(event, widget.instanceId, 'move')}
                  onMoveBlur={() => onBlur(widget.instanceId, 'move')}
                  onRemove={() => removeWidget(widget.instanceId)}
                  onToggleChannel={(channelId) => toggleChannel(widget.instanceId, channelId)}
                />
              </div>
            );
          })}
        </Responsive>
      </div>
    </section>
  );
}
