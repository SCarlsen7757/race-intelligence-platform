import type { Dispatch, KeyboardEvent, SetStateAction } from 'react';
import { useCallback, useMemo, useState } from 'react';
import { getLayoutItem, moveElement, verticalCompactor, type Layout } from 'react-grid-layout';
import type { SimDefinition } from '../sim/sim';
import { COLUMNS, type WallBreakpoint } from './breakpoints';
import { findPanel } from './catalogue';
import { fitToGrid, geometryAt, layoutAt, withGeometryAt } from './geometry';
import type { WallWidget, WidgetGeometry } from './wallView';

/**
 * The grid's own collision and compaction algorithm — the same one the pointer path uses.
 *
 * `<Responsive>` defaults to this when no `compactor` prop is given, but the wall states it, so that
 * arranging by keyboard and by pointer use the exact same object.
 */
export const COMPACTOR = verticalCompactor;

/**
 * Arrow-key deltas, reused for both modes: in move mode they nudge `x`/`y`, and in resize mode the
 * same shape reads as `w`/`h` — Right/Down grow a tile exactly the way dragging its corner right or
 * down does, so one table serves both gestures.
 */
const ARROW_STEP: Record<string, { x: number; y: number }> = {
  ArrowLeft: { x: -1, y: 0 },
  ArrowRight: { x: 1, y: 0 },
  ArrowUp: { x: 0, y: -1 },
  ArrowDown: { x: 0, y: 1 },
};

export type ArrangeMode = 'move' | 'resize';

interface KeyboardArrangeOptions {
  sim: SimDefinition;
  widgets: WallWidget[];
  setWidgets: Dispatch<SetStateAction<WallWidget[]>>;
  breakpoint: WallBreakpoint;
  /** Writes a layout back to the wall, the same way the grid's own gestures do. */
  applyLayout: (layout: Layout) => void;
}

/** Moving and resizing tiles with the arrow keys, for whoever cannot drag them. */
export function useKeyboardArrange({
  sim,
  widgets,
  setWidgets,
  breakpoint,
  applyLayout,
}: KeyboardArrangeOptions) {
  /**
   * The tile currently being moved or resized by keyboard, if any.
   *
   * At most one at a time, the same as a pointer drag: starting to arrange a second tile while the
   * first is still active would leave the question of what Escape on the second one is supposed to
   * undo for the first.
   */
  const [arrangement, setArrangement] = useState<{
    instanceId: string;
    mode: ArrangeMode;
    origin: WidgetGeometry;
  } | null>(null);

  /**
   * Enters an arrange mode from the grip (move) or the resize handle (resize), snapshotting the
   * geometry to restore on Escape.
   *
   * The snapshot is the *stored* geometry (`geometryAt`), not the grid's fitted view of it, because
   * that is what `cancelArrange` writes back through `withGeometryAt` — the same representation the
   * wall already persists in.
   */
  const beginArrange = useCallback(
    (instanceId: string, mode: ArrangeMode) => {
      const widget = widgets.find((candidate) => candidate.instanceId === instanceId);
      if (widget === undefined) {
        return;
      }

      setArrangement({ instanceId, mode, origin: geometryAt(widget, breakpoint) });
    },
    [widgets, breakpoint],
  );

  /**
   * Applies one arrow-key press to the tile currently being arranged.
   *
   * Reuses the grid's own collision and compaction primitives — `moveElement` for a move,
   * `COMPACTOR.compact` for both — rather than a second implementation of what "does this land on
   * top of another tile" means. Built from a freshly derived `layoutAt(...)`, never from the
   * memoised `layouts[breakpoint]`: that array is reused across renders by identity, and mutating an
   * item inside it (which is what `moveElement` and a resize both do) would leak into whatever the
   * grid renders next, before `applyLayout` has had a chance to replace it.
   */
  const stepArrange = useCallback(
    (dx: number, dy: number) => {
      if (arrangement === null) {
        return;
      }

      const widget = widgets.find((candidate) => candidate.instanceId === arrangement.instanceId);
      if (widget === undefined) {
        return;
      }

      const layout = layoutAt(widgets, sim, breakpoint);
      const item = getLayoutItem(layout, arrangement.instanceId);
      if (item === undefined) {
        return;
      }

      const columns = COLUMNS[breakpoint];

      if (arrangement.mode === 'resize') {
        const fitted = fitToGrid(widget, sim, breakpoint, {
          x: item.x,
          y: item.y,
          w: item.w + dx,
          h: item.h + dy,
        });
        item.x = fitted.x;
        item.w = fitted.w;
        item.h = fitted.h;
        applyLayout(COMPACTOR.compact(layout, columns));
        return;
      }

      // Clamped before moveElement rather than after: fitToGrid is what keeps a nudge from putting
      // the tile off the right edge or above the top row, the same floor a pointer drag gets for
      // free from the grid's own bounds.
      const fitted = fitToGrid(widget, sim, breakpoint, {
        x: item.x + dx,
        y: Math.max(0, item.y + dy),
        w: item.w,
        h: item.h,
      });
      const moved = moveElement(
        layout,
        item,
        fitted.x,
        fitted.y,
        true,
        false,
        COMPACTOR.type,
        columns,
        COMPACTOR.allowOverlap,
      );
      applyLayout(COMPACTOR.compact(moved, columns));
    },
    [arrangement, widgets, sim, breakpoint, applyLayout],
  );

  /** Leaves the current arrange mode. The geometry is already live, so there is nothing to write. */
  const commitArrange = useCallback(() => {
    setArrangement(null);
  }, []);

  /** Leaves the current arrange mode and puts the tile back where it was when it started. */
  const cancelArrange = useCallback(() => {
    if (arrangement === null) {
      return;
    }

    const { instanceId, origin } = arrangement;
    setWidgets((current) =>
      current.map((widget) =>
        widget.instanceId === instanceId ? withGeometryAt(widget, breakpoint, origin) : widget,
      ),
    );
    setArrangement(null);
  }, [arrangement, setWidgets, breakpoint]);

  /**
   * Wired to both the grip and the resize handle. Enter/Space starts the matching mode; once
   * active, arrow keys nudge, Enter commits, Escape reverts — mirroring mouse-down / drag / mouse-up
   * for a control a pointer drag was never going to reach.
   */
  const handleArrangeKeyDown = useCallback(
    (event: KeyboardEvent, instanceId: string, mode: ArrangeMode) => {
      const isActive = arrangement?.instanceId === instanceId && arrangement.mode === mode;

      if (!isActive) {
        if (event.key === 'Enter' || event.key === ' ') {
          event.preventDefault();
          beginArrange(instanceId, mode);
        }
        return;
      }

      const step = ARROW_STEP[event.key];
      if (step !== undefined) {
        event.preventDefault();
        stepArrange(step.x, step.y);
        return;
      }

      if (event.key === 'Enter') {
        event.preventDefault();
        commitArrange();
      } else if (event.key === 'Escape') {
        event.preventDefault();
        cancelArrange();
      }
    },
    [arrangement, beginArrange, stepArrange, commitArrange, cancelArrange],
  );

  /**
   * Losing focus mid-arrange commits rather than reverting, the same as a pointer drag's mouse-up:
   * tabbing away is not a cancel gesture, and there is no focus trap holding a keyboard user inside
   * whichever tile they started arranging.
   */
  const handleArrangeBlur = useCallback(
    (instanceId: string, mode: ArrangeMode) => {
      if (arrangement?.instanceId === instanceId && arrangement.mode === mode) {
        commitArrange();
      }
    },
    [arrangement, commitArrange],
  );

  /** What the live region announces while a keyboard arrange is in progress. */
  const announcement = useMemo(() => {
    if (arrangement === null) {
      return '';
    }

    const widget = widgets.find((candidate) => candidate.instanceId === arrangement.instanceId);
    const title = findPanel(sim, widget?.widgetId ?? '')?.title ?? widget?.widgetId ?? 'widget';
    const verb = arrangement.mode === 'move' ? 'Arranging' : 'Resizing';
    const action = arrangement.mode === 'move' ? 'move' : 'resize';

    return `${verb} ${title}. Arrow keys ${action}. Enter to place, Escape to cancel.`;
  }, [arrangement, widgets, sim]);

  return {
    arrangement,
    announcement,
    onKeyDown: handleArrangeKeyDown,
    onBlur: handleArrangeBlur,
  };
}
