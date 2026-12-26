import {
  createContext,
  Fragment,
  useContext,
  useEffect,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent,
} from 'react';
import { HELP_ICON, HelpButton, useGuide } from '../guide/GuideContext';
import type { ShownCharts } from './catalogue';
import { ChartList } from './ChartList';
import { PartsDialog } from './PartsDialog';
import { isShortcut } from '../ui/buttons';
import { TryAgain } from '../ui/TryAgain';
import { useSaid } from '../ui/useSaid';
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
import { useScrollStop } from './useScrollStop';

/** A chart dropped nearer to an edge than this goes beside it, and otherwise they change places. */
const EDGE = 0.25;
/** How far an arrow key moves a line. */
const STEP_PX = 24;
/** Less than this is a press with an unsteady hand, in pixels. */
const DRAG_PX = 6;

/** A chart on its way to another place. */
interface Held {
  readonly pane: ChartPane;
  readonly name: string;
  /** Otherwise it was pressed, and the next press says where it goes. */
  readonly isDragged: boolean;
}

type Drop = Side | 'middle';

interface Target {
  readonly pane: ChartPane;
  readonly to: Drop;
}

interface Arranging {
  readonly charts: ShownCharts;
  readonly editing: boolean;
  readonly arrange: (change: (root: Pane) => Pane | null, what?: string) => void;
  /** Opens the list of charts, and does this with the one chosen. */
  readonly choose: (title: string, use: (pane: ChartPane) => void) => void;
  readonly held: Held | null;
  readonly hold: (held: Held | null) => void;
  /** Where what is held would go. */
  readonly target: Target | null;
  readonly aim: (target: Target | null) => void;
  readonly put: (pane: ChartPane, target: Target) => void;
  /** The place at this point of the window, unless it is where this chart is already. */
  readonly targetAt: (x: number, y: number, held: ChartPane) => Target | null;
  /** Reads out what was done. */
  readonly say: (words: string) => void;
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
  const focusRef = useRef<ChartPane>(null);
  const box = useRef<HTMLDivElement>(null);
  const addButton = useRef<HTMLButtonElement>(null);
  const [said, say] = useSaid();
  const [holding, hold] = useState<Held | null>(null);
  const [target, setTarget] = useState<Target | null>(null);
  const [choosing, setChoosing] = useState<{
    title: string;
    use: (pane: ChartPane) => void;
  } | null>(null);
  const choose: Arranging['choose'] = (title, use) => setChoosing({ title, use });
  const root = tab.pane;
  // Another window can have taken it away, and Edit can have ended.
  const held =
    editing && holding !== null && chartsOf(root).includes(holding.pane) ? holding : null;
  const nameOf = ({ chart }: ChartPane) => charts.get(chart)?.name ?? chart;
  const aim = (next: Target | null) =>
    setTarget((now) => (now?.pane === next?.pane && now?.to === next?.to ? now : next));
  const letGo = () => {
    hold(null);
    setTarget(null);
  };
  if (holding !== null && held === null) {
    // Or it would be held again in the next Edit, without a word.
    letGo();
  }
  const put = (pane: ChartPane, { pane: other, to }: Target) => {
    letGo();
    focusRef.current = pane;
    arrange((now) => {
      const next = to === 'middle' ? swap(now, pane, other) : moveBeside(now, pane, other, to);
      if (next !== now) {
        say(
          to === 'middle'
            ? `${nameOf(pane)} and ${nameOf(other)} have changed places`
            : `${nameOf(pane)} is ${BESIDE[to]} ${nameOf(other)}`,
        );
      }
      return next;
    });
  };
  /** As it is now. Another window can change it while a chart is on its way. */
  const latest = useRef(root);
  useEffect(() => {
    latest.current = root;
  }, [root]);
  const targetAt = (x: number, y: number, pane: ChartPane): Target | null => {
    const under = document.elementFromPoint(x, y)?.closest('.pane');
    const at = under == null ? -1 : [...box.current!.querySelectorAll('.pane')].indexOf(under);
    const found = chartsOf(latest.current)[at];
    // So that a pane at the edge can be reached when there is no room for all of them.
    under?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
    return found === undefined || found === pane ? null : { pane: found, to: dropAt(under!, x, y) };
  };

  // The last chart was removed, and the button for that with it.
  const isEmpty = root === null;
  useEffect(() => {
    if (isEmpty && layout.editing && document.activeElement === document.body) {
      addButton.current!.focus();
    }
  }, [isEmpty, layout.editing]);

  return (
    <>
      <p className="visually-hidden" role="status">
        {said}
      </p>
      {root === null ? (
        <div className="panes__empty">
          <button
            ref={addButton}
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
        <ArrangingContext
          value={{
            charts,
            editing,
            arrange,
            choose,
            held,
            hold,
            target,
            aim,
            put,
            targetAt,
            say,
            focusRef,
          }}
        >
          <div
            ref={box}
            className="panes"
            data-editing={editing}
            style={least(root, charts)}
            onKeyDown={(event) => {
              if (event.key === 'Escape' && held !== null) {
                focusRef.current = held.pane;
                letGo();
                say(`${held.name} stays where it is`);
              }
            }}
          >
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
    if (isShortcut(event)) {
      return;
    }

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

const BESIDE: Readonly<Record<Side, string>> = {
  left: 'to the left of',
  right: 'to the right of',
  top: 'above',
  bottom: 'below',
};

/** Where in a pane this point of the window is. */
function dropAt(pane: Element, clientX: number, clientY: number): Drop {
  const { left, top, width, height } = pane.getBoundingClientRect();
  const x = (clientX - left) / width;
  const y = (clientY - top) / height;
  const near = Math.min(x, 1 - x, y, 1 - y);
  if (!(near < EDGE)) {
    return 'middle';
  }

  return near === x ? 'left' : near === 1 - x ? 'right' : near === y ? 'top' : 'bottom';
}

function ChartFrame({ pane }: { pane: ChartPane }) {
  const { charts, editing, arrange, held, target, aim, put } = useArranging();
  const chart = charts.get(pane.chart);
  const name = chart?.name ?? pane.chart;
  const frame = useRef<HTMLElement>(null);
  /** The one whose parts are being chosen. Another window can put another one here, also of the same chart. */
  const [choosing, setChoosing] = useState<ChartPane | null>(null);

  return (
    <section
      ref={frame}
      className="pane"
      {...(editing && { tabIndex: -1 })}
      aria-label={name}
      data-drop={target?.pane === pane ? target.to : undefined}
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
      {held !== null && !held.isDragged && held.pane !== pane && (
        <button
          type="button"
          className="pane__target"
          aria-label={`Change places with ${name}`}
          onFocus={() => aim({ pane, to: 'middle' })}
          onBlur={() => aim(null)}
          onPointerMove={({ currentTarget, clientX, clientY }) =>
            aim({ pane, to: dropAt(currentTarget, clientX, clientY) })
          }
          onPointerLeave={() => aim(null)}
          onClick={({ currentTarget, clientX, clientY, detail }) =>
            // From the keyboard it was not pressed at a place.
            put(held.pane, {
              pane,
              to: detail === 0 ? 'middle' : dropAt(currentTarget, clientX, clientY),
            })
          }
        />
      )}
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
  const box = useRef<HTMLDivElement>(null);
  const isStop = useScrollStop(box);

  return (
    <div
      ref={box}
      className="pane__chart"
      // A place for the focus to go when a button in it is gone. In Edit that is the pane, because this is inert.
      {...(!still && { tabIndex: isStop ? 0 : -1 })}
      {...(isStop && { role: 'group', 'aria-label': chart?.name })}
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

const ARROWS: Readonly<Record<string, readonly [x: number, y: number, Side, words: string]>> = {
  ArrowLeft: [-1, 0, 'left', 'to the left'],
  ArrowRight: [1, 0, 'right', 'to the right'],
  ArrowUp: [0, -1, 'top', 'up'],
  ArrowDown: [0, 1, 'bottom', 'down'],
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
  const { charts, arrange, choose, held, hold, aim, put, targetAt, say, focusRef } = useArranging();
  const openGuide = useGuide();
  const grip = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (focusRef.current === pane) {
      focusRef.current = null;
      grip.current!.focus();
    }
  });
  /** Ends the drag without moving anything. */
  const stopDrag = useRef<() => void>(null);
  useEffect(() => () => stopDrag.current?.(), []);
  /** The browser tells of a press after a drag too. */
  const wasDragged = useRef(false);
  const isHeld = held?.pane === pane;

  const grab = (down: PointerEvent<HTMLElement>) => {
    wasDragged.current = false;
    if (down.button !== 0 || !down.isPrimary) {
      return;
    }

    const element = down.currentTarget;
    const { pointerId, clientX, clientY } = down;
    const end = new AbortController();
    let target: Target | null = null;
    const on = (type: string, act: (at: globalThis.PointerEvent) => void) =>
      element.addEventListener(
        type,
        (event) => {
          const at = event as globalThis.PointerEvent;
          // A second finger takes no part in it.
          if (at.pointerId === pointerId) {
            act(at);
          }
        },
        { signal: end.signal },
      );
    const stop = () => {
      end.abort();
      stopDrag.current = null;
      if (wasDragged.current) {
        hold(null);
        aim(null);
      }
    };
    stopDrag.current = stop;
    element.setPointerCapture(pointerId);
    on('pointermove', (at) => {
      if (!wasDragged.current) {
        if (Math.hypot(at.clientX - clientX, at.clientY - clientY) < DRAG_PX) {
          return;
        }

        wasDragged.current = true;
        hold({ pane, name, isDragged: true });
      }

      target = targetAt(at.clientX, at.clientY, pane);
      aim(target);
    });
    on('pointerup', () => {
      stop();
      if (target !== null) {
        put(pane, target);
      }
    });
    on('pointercancel', stop);
  };

  const press = () => {
    aim(null);
    if (isHeld) {
      hold(null);
      say(`${name} stays where it is`);
    } else {
      hold({ pane, name, isDragged: false });
      say(
        `${name} is held. Go to the chart to change places with, or move it with the arrow keys.`,
      );
    }
  };

  const move = (key: string, isStep: boolean) => {
    const [, , side, words] = ARROWS[key]!;
    const next = neighbour(grip.current!, key);
    arrange((root) => {
      const beside = next === null ? null : (chartsOf(root)[next] ?? null);
      const moved = isStep
        ? step(root, pane, side, beside)
        : beside === null
          ? root
          : swap(root, pane, beside);
      if (moved === root) {
        say(`${name} cannot go further ${words}`);
      } else {
        focusRef.current = pane;
        say(
          isStep || beside === null
            ? `${name} has moved ${words}`
            : `${name} and ${charts.get(beside.chart)?.name ?? beside.chart} have changed places`,
        );
      }
      return moved;
    });
  };

  return (
    <div className="pane__bar">
      <div
        ref={grip}
        role="button"
        tabIndex={0}
        className="pane__grip"
        aria-label={`Move ${name}`}
        aria-pressed={isHeld}
        title="Drag it, or press it and then where it goes. The arrow keys move it too, with or without Shift."
        onPointerDown={grab}
        onClick={() => {
          if (!wasDragged.current) {
            press();
          }
          wasDragged.current = false;
        }}
        onKeyDown={(event) => {
          if (isShortcut(event)) {
            return;
          }

          if (event.key === 'Escape') {
            stopDrag.current?.();
          } else if (event.key === 'Enter' || event.key === ' ') {
            event.preventDefault();
            // Not again and again while the key is down.
            if (!event.repeat) {
              press();
            }
          } else if (event.key in ARROWS) {
            event.preventDefault();
            move(event.key, event.shiftKey);
          }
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
