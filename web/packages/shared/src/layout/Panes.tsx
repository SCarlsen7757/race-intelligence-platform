import {
  createContext,
  Fragment,
  useContext,
  useEffect,
  useRef,
  useState,
  type DragEvent,
  type KeyboardEvent,
  type PointerEvent,
} from 'react';
import { HELP_ICON, HelpButton, useGuide } from '../guide/GuideContext';
import type { ShownCharts } from './catalogue';
import { ChartList } from './ChartList';
import { PartsDialog } from './PartsDialog';
import { TryAgain } from '../ui/TryAgain';
import {
  chartsOf,
  leastSize,
  moveBeside,
  placeBeside,
  remove,
  replace,
  resize,
  step,
  swap,
  type ChartPane,
  type Pane,
  type Side,
  type SplitPane,
} from './pane';
import { chosenParts } from './parts';
import { leastOf, type Layout } from './useLayout';

/** A chart dropped nearer to an edge than this goes beside it, and otherwise they change places. */
const EDGE = 0.25;
/** How far an arrow key moves a line. */
const STEP_PX = 24;

interface Arranging {
  readonly charts: ShownCharts;
  readonly editing: boolean;
  readonly arrange: (change: (root: Pane) => Pane | null, what?: string) => void;
  /** Opens the list of charts, and does this with the one chosen. */
  readonly choose: (title: string, use: (pane: ChartPane) => void) => void;
  /** The chart that the mouse has hold of. */
  readonly draggedRef: { current: ChartPane | null };
  /** The chart to give the keyboard back to when it is drawn in its new place. */
  readonly focusRef: { current: ChartPane | null };
}

const ArrangingContext = createContext<Arranging | null>(null);
const useArranging = () => useContext(ArrangingContext)!;

/** The charts of the tab on screen, side by side. Together they always fill the room they get. */
export function Panes({ layout, charts }: { layout: Layout; charts: ShownCharts }) {
  const { tab } = layout;
  const editing = layout.editing && !tab.fixed;
  const arrange: Arranging['arrange'] = (change, what) =>
    layout.arrange((now) => (now === null ? null : change(now)), what);
  const draggedRef = useRef<ChartPane>(null);
  const focusRef = useRef<ChartPane>(null);
  const [choosing, setChoosing] = useState<{
    title: string;
    use: (pane: ChartPane) => void;
  } | null>(null);
  const choose: Arranging['choose'] = (title, use) => setChoosing({ title, use });
  const root = tab.pane;

  return (
    <>
      {root === null ? (
        <div className="panes__empty">
          <button
            type="button"
            className="button"
            onClick={() => {
              layout.edit(true);
              choose('Add a chart', (added) =>
                layout.arrange((now) =>
                  now === null ? added : placeBeside(now, now, 'right', added),
                ),
              );
            }}
          >
            Add a chart
          </button>
        </div>
      ) : (
        <ArrangingContext value={{ charts, editing, arrange, choose, draggedRef, focusRef }}>
          <div className="panes" data-editing={editing} style={least(root, charts)}>
            <Tree pane={root} />
          </div>
        </ArrangingContext>
      )}
      {choosing !== null && (
        <ChartList
          charts={charts}
          title={choosing.title}
          onClose={() => setChoosing(null)}
          onChoose={(chart) => {
            const pane = { chart };
            focusRef.current = pane;
            choosing.use(pane);
            setChoosing(null);
          }}
        />
      )}
    </>
  );
}

/** Text is larger on a large screen, and then a chart needs more room too. */
function least(pane: Pane, charts: ShownCharts) {
  const { width, height } = leastSize(pane, leastOf(charts));
  return {
    minWidth: `calc(${width}px * var(--zoom))`,
    minHeight: `calc(${height}px * var(--zoom))`,
  };
}

function Tree({ pane }: { pane: Pane }) {
  return 'split' in pane ? <Split pane={pane} /> : <ChartFrame pane={pane} />;
}

function Split({ pane }: { pane: SplitPane }) {
  const { charts, editing, arrange } = useArranging();
  const box = useRef<HTMLDivElement>(null);
  /** While a line is being moved. Saved when it is let go. */
  const [sizes, setSizes] = useState<readonly number[] | null>(null);
  const isRow = pane.split === 'row';
  const nameOf = (part: Pane) =>
    chartsOf(part)
      .map(({ chart }) => charts.get(chart)?.name ?? chart)
      .join(', ');

  /** The sizes with the line after this part moved, as far as the least sizes allow. */
  const moved = (i: number, by: number, now: readonly Measured[]) => {
    const [one, other] = [now[i]!, now[i + 1]!];
    const far = Math.max(
      Math.min(0, one.least - one.size),
      Math.min(Math.max(0, other.size - other.least), by),
    );
    return now.map(({ size }, at) => size + (at === i ? far : at === i + 1 ? -far : 0));
  };
  const measure = () =>
    [...box.current!.children]
      .filter((child) => child.classList.contains('split__part'))
      .map((part): Measured => {
        const { width, height } = part.getBoundingClientRect();
        const { minWidth, minHeight } = getComputedStyle(part);
        return {
          size: isRow ? width : height,
          least: Number.parseFloat(isRow ? minWidth : minHeight) || 0,
        };
      });
  const total = pane.parts.reduce((sum, { size }, i) => sum + (sizes?.[i] ?? size), 0);

  const grab = (i: number) => (down: PointerEvent<HTMLElement>) => {
    if (down.button !== 0) {
      return;
    }

    const line = down.currentTarget;
    const now = measure();
    const place = (event: { clientX: number; clientY: number }) =>
      isRow ? event.clientX : event.clientY;
    const from = place(down);
    let next: readonly number[] = now.map(({ size }) => size);
    const move = (event: globalThis.PointerEvent) => {
      next = moved(i, place(event) - from, now);
      setSizes(next);
    };
    const end = (event: globalThis.PointerEvent) => {
      line.removeEventListener('pointermove', move);
      line.removeEventListener('pointerup', end);
      line.removeEventListener('pointercancel', end);
      if (event.type === 'pointerup' && place(event) !== from) {
        arrange((root) => resize(root, pane, next));
      }
      setSizes(null);
    };
    line.setPointerCapture(down.pointerId);
    line.addEventListener('pointermove', move);
    line.addEventListener('pointerup', end);
    line.addEventListener('pointercancel', end);
  };
  const press = (i: number) => (event: KeyboardEvent) => {
    const by = (isRow ? { ArrowLeft: -1, ArrowRight: 1 } : { ArrowUp: -1, ArrowDown: 1 })[
      event.key as 'ArrowLeft'
    ];
    if (by !== undefined) {
      event.preventDefault();
      const next = moved(i, by * STEP_PX, measure());
      arrange((root) => resize(root, pane, next), 'resize');
    }
  };

  return (
    <div ref={box} className="split" data-split={pane.split}>
      {pane.parts.map((part, i) => (
        <Fragment key={i}>
          {i > 0 && (
            <div
              className="split__line"
              {...(editing && {
                role: 'separator',
                tabIndex: 0,
                'aria-orientation': isRow ? 'vertical' : 'horizontal',
                'aria-label': `Between ${nameOf(pane.parts[i - 1]!.pane)} and ${nameOf(part.pane)}`,
                'aria-valuemin': 0,
                'aria-valuemax': 100,
                'aria-valuenow': Math.round(
                  (pane.parts
                    .slice(0, i)
                    .reduce((sum, { size }, at) => sum + (sizes?.[at] ?? size), 0) /
                    total) *
                    100,
                ),
                onPointerDown: grab(i - 1),
                onKeyDown: press(i - 1),
              })}
            />
          )}
          <div
            className="split__part"
            style={{
              ...least(part.pane, charts),
              flexGrow: ((sizes?.[i] ?? part.size) / total) * 100,
            }}
          >
            <Tree pane={part.pane} />
          </div>
        </Fragment>
      ))}
    </div>
  );
}

interface Measured {
  readonly size: number;
  readonly least: number;
}

type Drop = Side | 'middle';

/** Where in a pane the mouse is. */
function dropAt(event: DragEvent<HTMLElement>): Drop {
  const { left, top, width, height } = event.currentTarget.getBoundingClientRect();
  const x = (event.clientX - left) / width;
  const y = (event.clientY - top) / height;
  const near = Math.min(x, 1 - x, y, 1 - y);
  if (!(near < EDGE)) {
    return 'middle';
  }

  return near === x ? 'left' : near === 1 - x ? 'right' : near === y ? 'top' : 'bottom';
}

function ChartFrame({ pane }: { pane: ChartPane }) {
  const { charts, editing, arrange, draggedRef } = useArranging();
  const chart = charts.get(pane.chart);
  const name = chart?.name ?? pane.chart;
  const [drop, setDrop] = useState<Drop | null>(null);
  const frame = useRef<HTMLElement>(null);
  /** The one whose parts are being chosen. Another window can put another one here, also of the same chart. */
  const [choosing, setChoosing] = useState<ChartPane | null>(null);

  return (
    <section
      ref={frame}
      className="pane"
      aria-label={name}
      data-drop={drop}
      onDragOver={(event) => {
        if (draggedRef.current !== null && draggedRef.current !== pane) {
          event.preventDefault();
          setDrop(dropAt(event));
        }
      }}
      onDragLeave={(event) => {
        if (!event.currentTarget.contains(event.relatedTarget as Node | null)) {
          setDrop(null);
        }
      }}
      onDrop={(event) => {
        event.preventDefault();
        setDrop(null);
        const from = draggedRef.current;
        // The end of the drag is told to where it began, and that may be gone by then.
        draggedRef.current = null;
        if (from !== null && from !== pane) {
          const to = dropAt(event);
          arrange((root) =>
            to === 'middle' ? swap(root, from, pane) : moveBeside(root, from, pane, to),
          );
        }
      }}
    >
      {!editing && chart !== undefined && <HelpButton name={name} page={chart.guide} />}
      {editing && (
        <Bar
          pane={pane}
          name={name}
          guide={chart?.guide}
          onParts={
            chart === undefined || chart.parts.length === 0 ? undefined : () => setChoosing(pane)
          }
        />
      )}
      <ChartBody pane={pane} charts={charts} still={editing} />
      {editing && chart !== undefined && choosing === pane && (
        <PartsDialog
          chart={chart}
          show={pane.show}
          beside={frame}
          onClose={() => setChoosing(null)}
          onShow={(show, what) => {
            const changed = { chart: pane.chart, ...(show !== undefined && { show }) };
            arrange((root) => replace(root, pane, changed), what);
            setChoosing(changed);
          }}
        />
      )}
    </section>
  );
}

/** On a phone there is room for two of these beside each other. */
const NARROW = 150;

/** One chart in the room it has, or why there is none. */
export function ChartBody({
  pane: { chart: id, show },
  charts,
  still = false,
  help = false,
}: {
  pane: ChartPane;
  charts: ShownCharts;
  /** Whether nothing in it can be used just now. */
  still?: boolean;
  /** Whether the way to its page of the guide is in it. */
  help?: boolean;
}) {
  const chart = charts.get(id);
  const missing = chart === undefined ? 'This version has no such chart' : chart.missing;
  const chosen = chart === undefined ? null : chosenParts(chart, show);

  return (
    <div
      className="pane__chart"
      data-narrow={chart !== undefined && chart.least.width <= NARROW}
      data-chosen={chosen !== null}
      // The way to try again is still there.
      inert={still && missing === null}
    >
      {help && chart !== undefined && (
        <>
          <HelpButton name={chart.name} page={chart.guide} />
          <h2 className="pane__name">{chart.name}</h2>
        </>
      )}
      {chart === undefined || missing !== null ? (
        <p className="pane__missing">
          <b>{chart?.name ?? id}</b> {missing}
          {chart?.retry !== undefined && <TryAgain retry={chart.retry} />}
        </p>
      ) : (
        <chart.Component show={chosen ?? chart.usual} />
      )}
    </div>
  );
}

const ARROWS: Readonly<Record<string, readonly [x: number, y: number, Side]>> = {
  ArrowLeft: [-1, 0, 'left'],
  ArrowRight: [1, 0, 'right'],
  ArrowUp: [0, -1, 'top'],
  ArrowDown: [0, 1, 'bottom'],
};

/** The nearest chart in this direction, by where the panes are on the screen. */
function neighbour(grip: HTMLElement, key: string): number | null {
  const [x, y] = ARROWS[key]!;
  const panes = [...grip.closest('.panes')!.querySelectorAll('.pane')];
  const own = grip.closest('.pane')!;
  const centre = (pane: Element) => {
    const { left, top, width, height } = pane.getBoundingClientRect();
    return [left + width / 2, top + height / 2] as const;
  };
  const [ownX, ownY] = centre(own);
  const found = panes
    .map((pane, i) => {
      const [paneX, paneY] = centre(pane);
      const along = (paneX - ownX) * x + (paneY - ownY) * y;
      const across = Math.abs((paneX - ownX) * y) + Math.abs((paneY - ownY) * x);
      return { i, along, far: along + 2 * across, own: pane === own };
    })
    .filter(({ along, own: self }) => !self && along > 1)
    .sort((a, b) => a.far - b.far);

  return found[0]?.i ?? null;
}

/** What can be done with a chart in Edit. */
function Bar({
  pane,
  name,
  guide,
  onParts,
}: {
  pane: ChartPane;
  name: string;
  /** The page about it. */
  guide: string | undefined;
  /** Absent when there is nothing to choose in it. */
  onParts: (() => void) | undefined;
}) {
  const { arrange, choose, draggedRef, focusRef } = useArranging();
  const openGuide = useGuide();
  const grip = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (focusRef.current === pane) {
      focusRef.current = null;
      grip.current!.focus();
    }
  }, [focusRef, pane]);

  return (
    <div className="pane__bar">
      {/* Firefox cannot drag a button. */}
      <div
        ref={grip}
        role="button"
        tabIndex={0}
        className="pane__grip"
        aria-label={`Move ${name}`}
        title="Drag to move, or use the arrow keys with or without Shift"
        draggable
        onDragStart={(event) => {
          draggedRef.current = pane;
          event.dataTransfer.effectAllowed = 'move';
          event.dataTransfer.setData('text/plain', name);
        }}
        onDragEnd={() => {
          draggedRef.current = null;
        }}
        onKeyDown={(event) => {
          const side = ARROWS[event.key]?.[2];
          if (side === undefined) {
            return;
          }

          event.preventDefault();
          const next = neighbour(event.currentTarget, event.key);
          const { shiftKey } = event;
          arrange((root) => {
            const beside = next === null ? null : (chartsOf(root)[next] ?? null);
            const moved = shiftKey
              ? step(root, pane, side, beside)
              : beside === null
                ? root
                : swap(root, pane, beside);
            focusRef.current = moved === root ? null : pane;
            return moved;
          });
        }}
      >
        {name}
      </div>
      {openGuide !== null && guide !== undefined && (
        <Action
          label="Help"
          name={name}
          icon={HELP_ICON}
          onClick={() => openGuide(guide, grip.current)}
        />
      )}
      {onParts !== undefined && (
        <Action
          label="Choose what to show"
          name={name}
          icon="M1.5 3.5l1.5 1.5 2.5-3M1.5 11l1.5 1.5 2.5-3M8 4h6.5M8 11.5h6.5"
          onClick={onParts}
        />
      )}
      <Action
        label="Add a chart to the right"
        name={name}
        icon="M1.5 2.5h13v11h-13zM8 2.5v11M11.2 6v4M9.2 8h4"
        onClick={() =>
          choose(`Add to the right of ${name}`, (added) =>
            arrange((root) => placeBeside(root, pane, 'right', added)),
          )
        }
      />
      <Action
        label="Add a chart below"
        name={name}
        icon="M1.5 2.5h13v11h-13zM1.5 8h13M8 9v3.6M6.2 10.8h3.6"
        onClick={() =>
          choose(`Add below ${name}`, (added) =>
            arrange((root) => placeBeside(root, pane, 'bottom', added)),
          )
        }
      />
      <Action
        label="Show another chart here"
        name={name}
        icon="M1.5 5h11M9.5 2l3 3-3 3M14.5 11h-11M6.5 8l-3 3 3 3"
        onClick={() =>
          choose(`Instead of ${name}`, (added) => arrange((root) => replace(root, pane, added)))
        }
      />
      <Action
        label="Remove"
        name={name}
        icon="M3 3l10 10M13 3L3 13"
        onClick={() => {
          arrange((root) => {
            const left = remove(root, pane);
            focusRef.current = chartsOf(left)[0] ?? null;
            return left;
          });
        }}
      />
    </div>
  );
}

function Action({
  label,
  name,
  icon,
  onClick,
}: {
  label: string;
  /** The chart it is for. */
  name: string;
  icon: string;
  onClick: () => void;
}) {
  return (
    <button type="button" aria-label={`${label}: ${name}`} title={label} onClick={onClick}>
      <svg viewBox="0 0 16 16" aria-hidden="true">
        <path d={icon} />
      </svg>
    </button>
  );
}
