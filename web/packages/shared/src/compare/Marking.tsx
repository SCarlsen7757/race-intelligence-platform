import { useCallback, useRef, useState, type KeyboardEvent, type PointerEvent } from 'react';
import { writeWithin, type Ends, type Selection } from './moments';
import { useMarks } from './SampledView';
import type { RelationAxis } from './simLaps';
import { colours, useCanvas } from './useCanvas';

/** Where the values of a chart are on its canvas. They go from the first to the last over all of it. */
export interface PlotScale {
  readonly x: readonly [number, number];
  /** Null when it is only the values across that can be marked. */
  readonly y: readonly [number, number] | null;
  /** How high the plot is, in pixels. The numbers of the axis are below it. */
  readonly height: number;
}

/** A place in a plot, as shares of its width and, from the bottom, of its height. */
type Spot = readonly [across: number, up: number];

/** Less than this is a click with an unsteady hand, in pixels. */
const DRAG = 4;
/** This close to the edge of the plot is at it, and everything beyond is marked too. */
const EDGE = 0.005;
/** A box flatter than this, in pixels, is only meant in the other direction. */
const FLAT = 6;
const FLAT_SIDE = 0.25;
/** The least number of values along an axis that can be told apart. */
const FINEST = 1000;
const KEY_STEPS = 40;
const KEY_FAST = 5;

const within = (share: number) => Math.min(1, Math.max(0, share));

/** 0.1 + 0.2 is 0.3, and not a little more. */
const withoutNoise = (value: number) => Number(value.toPrecision(12));

/** The values between two places on an axis. With `bins` it is whole ones. */
export function endsBetween(
  [low, high]: readonly [number, number],
  one: number,
  other: number,
  bins?: number,
): Ends {
  let [from, to] = [Math.min(one, other), Math.max(one, other)];
  if (bins !== undefined) {
    // At the far edge it is the last bar, because there is none after it.
    from = Math.min(bins - 1, Math.floor(from * bins + EDGE)) / bins;
    to = Math.max(from + 1 / bins, Math.ceil(to * bins - EDGE) / bins);
  }
  // As fine as can be pointed at, however little the chart shows. Whole bars have their own ends.
  const step = 10 ** Math.floor(Math.log10((high - low) / FINEST));
  const value = (share: number) => {
    const exact = low + share * (high - low);
    return withoutNoise(bins === undefined ? Math.round(exact / step) * step : exact);
  };

  return [from <= EDGE ? -Infinity : value(from), to >= 1 - EDGE ? Infinity : value(to)];
}

const valueAt = (
  { name, unit }: Pick<RelationAxis, 'name' | 'unit'>,
  [low, high]: Ends,
  share: number,
) => `${name} ${writeWithin(low + share * (high - low), high - low)} ${unit}`.trim();

/** Over a chart: marks some of its values, with the mouse, a finger or the keyboard. */
export function Marking({
  chart,
  index,
  name,
  x,
  y,
  bins,
  scaleOf,
}: Pick<Selection, 'chart' | 'index'> & {
  name: string;
  x: Pick<RelationAxis, 'name' | 'unit'>;
  y?: Pick<RelationAxis, 'name' | 'unit'>;
  bins?: number;
  /** Null without room for a plot. Keep it the same between renders. */
  scaleOf: (width: number, height: number) => PlotScale | null;
}) {
  const { selection, onSelect } = useMarks();
  /** What is being marked. The address gets it when it is final. */
  const [draft, setDraft] = useState<Selection | null>(null);
  const [spot, setSpot] = useState<Spot | null>(null);
  /** Where that is, for people who cannot see it. */
  const [words, setWords] = useState<string>();
  const [known, setKnown] = useState(selection);
  if (known !== selection) {
    setKnown(selection);
    setDraft(null);
  }
  /** The end that stays where it is. */
  const drag = useRef<{ pointer: number; anchor: Spot; moved: boolean } | null>(null);
  const anchor = useRef<Spot | null>(null);

  const shown =
    draft ?? (selection?.chart === chart && selection.index === index ? selection : null);
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) => {
        const scale = scaleOf(width, height);
        if (scale !== null) {
          draw(g, width, scale, colours(g.canvas), shown, spot);
        }
      },
      [scaleOf, shown, spot],
    ),
  );
  const scale = () => scaleOf(canvas.current!.clientWidth, canvas.current!.clientHeight);

  const spotOf = ({ clientX, clientY }: { clientX: number; clientY: number }): Spot => {
    const box = canvas.current!.getBoundingClientRect();
    const share = (scale()?.height ?? 0) / canvas.current!.clientHeight;
    return [
      within((clientX - box.left) / box.width),
      within(1 - (clientY - box.top) / (box.height * share)),
    ];
  };
  /** Marks what is between them, but does not say yet that it is final. */
  const mark = (from: Spot, to: Spot, flat: number): Selection | null => {
    const plot = scale();
    if (plot === null) {
      return null;
    }

    const pixels = [canvas.current!.clientWidth, plot.height] as const;
    const size = (axis: 0 | 1) => Math.abs(from[axis] - to[axis]) * pixels[axis];
    // Also when compared with the other direction, or a small box would be flat in both.
    const isFlat = (axis: 0 | 1) =>
      size(axis) === 0 || (size(axis) < flat && size(axis) < size(axis === 0 ? 1 : 0) * FLAT_SIDE);
    // Back where it began there is no box.
    if (plot.y !== null && size(0) === 0 && size(1) === 0) {
      setDraft(null);
      return null;
    }

    const next: Selection = {
      chart,
      index,
      x:
        plot.y !== null && isFlat(0)
          ? [-Infinity, Infinity]
          : endsBetween(plot.x, from[0], to[0], bins),
      y:
        plot.y === null
          ? null
          : isFlat(1)
            ? [-Infinity, Infinity]
            : endsBetween(plot.y, from[1], to[1]),
    };
    setDraft(next);
    return next;
  };
  const finish = (last: Selection | null) => {
    anchor.current = null;
    if (last !== null) {
      onSelect(last);
    }
  };
  /** What a drag has marked when it gets here. Null while it can still be a click. */
  const dragTo = (event: PointerEvent): Selection | null => {
    const current = drag.current!;
    const now = spotOf(event);
    const { clientWidth, clientHeight } = canvas.current!;
    current.moved ||=
      Math.hypot(
        (now[0] - current.anchor[0]) * clientWidth,
        y === undefined ? 0 : (now[1] - current.anchor[1]) * clientHeight,
      ) >= DRAG;

    return current.moved ? mark(current.anchor, now, FLAT) : null;
  };
  const clear = () => {
    drag.current = null;
    anchor.current = null;
    setDraft(null);
    if (selection !== null) {
      onSelect(null);
    }
  };

  const keyDown = (event: KeyboardEvent) => {
    // Ctrl is ours here, for a longer step.
    if (event.altKey || event.metaKey) {
      return;
    }

    if (event.key === 'Escape') {
      clear();
      return;
    }

    const across = { ArrowLeft: -1, ArrowRight: 1 }[event.key] ?? 0;
    const up = y === undefined ? 0 : ({ ArrowDown: -1, ArrowUp: 1 }[event.key] ?? 0);
    if (across === 0 && up === 0) {
      return;
    }

    event.preventDefault();
    const steps = bins ?? KEY_STEPS;
    const size = event.ctrlKey ? KEY_FAST : 1;
    // In whole steps, so that going back ends in the same place.
    const moved = (share: number, by: number) => within(Math.round(share * steps + by) / steps);
    const start: Spot = spot ?? [Math.round(steps / 2) / steps, 0.5];
    const next: Spot = [moved(start[0], across * size), moved(start[1], up * size)];
    setSpot(next);
    const plot = scale();
    setWords(
      plot === null
        ? undefined
        : [
            valueAt(x, plot.x, next[0]),
            ...(y === undefined || plot.y === null ? [] : [valueAt(y, plot.y, next[1])]),
          ].join(', '),
    );
    if (event.shiftKey) {
      anchor.current ??= start;
      // Every step with a key is meant.
      mark(anchor.current, next, 0);
    } else {
      anchor.current = null;
    }
  };

  return (
    <div
      className="marking"
      role="slider"
      tabIndex={0}
      aria-label={`Mark moments in ${name}`}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={Math.round((spot?.[0] ?? 0.5) * 100)}
      aria-valuetext={words}
      onPointerDown={(event: PointerEvent) => {
        if (event.button === 0 && drag.current === null) {
          setSpot(null);
          drag.current = { pointer: event.pointerId, anchor: spotOf(event), moved: false };
          event.currentTarget.setPointerCapture(event.pointerId);
        }
      }}
      onPointerMove={(event: PointerEvent) => {
        if (drag.current?.pointer === event.pointerId) {
          dragTo(event);
        }
      }}
      onPointerUp={(event: PointerEvent) => {
        if (drag.current?.pointer !== event.pointerId) {
          return;
        }

        // The last move can be missing.
        const last = dragTo(event);
        drag.current = null;
        if (last === null) {
          clear();
        } else {
          finish(last);
        }
      }}
      onPointerCancel={(event: PointerEvent) => {
        if (drag.current?.pointer === event.pointerId) {
          drag.current = null;
          setDraft(null);
        }
      }}
      onKeyDown={keyDown}
      onKeyUp={(event) => {
        if (event.key === 'Shift') {
          finish(draft);
        }
      }}
      onBlur={() => {
        setSpot(null);
        finish(draft);
      }}
    >
      <canvas ref={canvas} />
    </div>
  );
}

function draw(
  g: CanvasRenderingContext2D,
  width: number,
  { x, y, height }: PlotScale,
  colour: (name: string) => string,
  selection: Selection | null,
  spot: Spot | null,
): void {
  const place = (value: number, [from, to]: Ends) => within((value - from) / (to - from));
  if (selection !== null) {
    const [left, right] = selection.x.map((end) => place(end, x) * width) as [number, number];
    const [bottom, top] =
      selection.y === null || y === null
        ? [height, 0]
        : (selection.y.map((end) => (1 - place(end, y)) * height) as [number, number]);
    g.fillStyle = colour('--ink');
    g.globalAlpha = 0.07;
    g.fillRect(left, top, right - left, bottom - top);
    g.globalAlpha = 1;
    g.strokeStyle = colour('--ink');
    g.lineWidth = 1.5;
    // Inside, or half of the line would be cut off at the edge.
    g.strokeRect(left + 0.75, top + 0.75, Math.max(0, right - left - 1.5), bottom - top - 1.5);
  }

  if (spot !== null) {
    g.fillStyle = colour('--ink');
    g.fillRect(Math.min(width - 1, spot[0] * width), 0, 1, height);
    if (y !== null) {
      g.fillRect(0, Math.min(height - 1, (1 - spot[1]) * height), width, 1);
    }
  }
}
