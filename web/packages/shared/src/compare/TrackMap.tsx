import { useCallback, useEffect, useMemo, useRef, type PointerEvent } from 'react';
import { useSim } from '../sim/sim';
import type { Loss } from '../lap/losses';
import type { Part } from './comparison';
import type { CornerPart } from './cornerTimes';
import { useCursor, type Cursor } from './cursor';
import type { Moments } from './moments';
import { drawMapCursor, drawTrackMap, placedOn } from './drawTrackMap';
import { lossStrengths } from './drawTrace';
import type { LapTrace, MapColour, Outline } from './simLaps';
import type { Track } from './track';
import {
  closestTo,
  numbersOf,
  onLap,
  partBetween,
  shapeOf,
  sharpestIn,
  strokesOfRows,
  strokesOfTime,
  valuesOf,
} from './circuit';
import type { Circuit } from './useCircuit';
import { colours, useCanvas } from './useCanvas';

interface TrackMapProps {
  track: Track;
  circuit: Circuit;
  /** The one in the address. */
  colour: string | undefined;
  onColour: (id: string | undefined) => void;
  lap: LapTrace | null;
  delta: Float64Array | null;
  /** Null until it is known where they are. */
  corners: readonly CornerPart[] | null;
  losses: readonly Loss[];
  /** Null when none are marked. */
  moments: Moments | null;
  part: Part | null;
  cursor: Cursor;
  onPart: (part: Part) => void;
  onPartDone: () => void;
  onLoss: (loss: Loss) => void;
}

const TIME = { id: 'time', name: 'Time lost' };
/** The direction of the track is measured over this far to each side. */
const REACH_METERS = 14;
/** The pointer is on the track when it is this close, in pixels. */
const CLOSE = 32;
/** While a part is being marked, the pointer goes this far along the lap at once, and not over to where the track passes close by. */
const JUMP = 0.08;
/** Less than this is a click with an unsteady hand, in pixels. */
const DRAG = 4;

/** The circuit from above, with what the lap did where. */
export function TrackMap(props: TrackMapProps) {
  const { map } = useSim().laps;
  const { circuit, delta, colour, onColour } = props;
  if (map === undefined) {
    return null;
  }

  if (circuit.missing || circuit.failed) {
    return (
      <div className="track-map">
        <p role="status" className="pane__missing">
          <b>Track map</b> {circuit.failed ? 'Could not be loaded' : 'Not recorded'}
        </p>
        {circuit.failed && (
          <button type="button" className="button" onClick={circuit.retry}>
            Try again
          </button>
        )}
      </div>
    );
  }

  const choices = [...(delta === null ? [] : [TIME]), ...map.colours];
  const chosen = choices.find(({ id }) => id === colour) ?? choices[0]!;
  const rows = map.colours.find(({ id }) => id === chosen.id) ?? null;

  return (
    <div className="track-map">
      {/* The one that says what is wrong above, already there when it does. */}
      <p role="status" />
      <div className="track-map__head">
        <h2>Track map</h2>
        {rows !== null && props.lap !== null && <Legend colour={rows} lap={props.lap} />}
        <select
          aria-label="Colour of the track map"
          value={chosen.id}
          onChange={({ target }) =>
            // Which one comes first depends on what is loaded, so only this one goes without saying.
            onColour(target.value === TIME.id ? undefined : target.value)
          }
        >
          {choices.map(({ id, name }) => (
            <option key={id} value={id}>
              {name}
            </option>
          ))}
        </select>
      </div>
      <div
        className="track-map__plot"
        style={{ aspectRatio: (circuit.outline && shapeOf(circuit.outline)) ?? undefined }}
      >
        {circuit.outline !== null && <Plot {...props} outline={circuit.outline} rows={rows} />}
      </div>
    </div>
  );
}

const SHADES = [0.2, 0.4, 0.6, 0.8, 1];

/** What the colours stand for. */
function Legend({ colour, lap }: { colour: MapColour; lap: LapTrace }) {
  const { laps } = useSim();

  return colour.rows.map((key, i) => {
    const row = laps.rows.find((candidate) => candidate.key === key)!;
    const ends = valuesOf(laps, key, lap);
    if (row.step === true || ends === null) {
      return null;
    }

    return row.fill === true ? (
      <span key={key} className="track-map__legend">
        <i style={{ background: `var(${row.colour})`, height: i === 0 ? 9 : 5 }} /> {row.name}
      </span>
    ) : (
      <span key={key} className="track-map__legend">
        {Math.round(ends[0])}
        {SHADES.map((shade) => (
          <i key={shade} style={{ background: `var(${row.colour})`, opacity: shade }} />
        ))}
        {Math.round(ends[1])} {row.unit}
      </span>
    );
  });
}

type PlotProps = TrackMapProps & { outline: Outline; rows: MapColour | null };

function Plot(props: PlotProps) {
  const { track, outline, rows, lap, delta, corners, moments, part, cursor } = props;
  const { laps } = useSim();
  const reach = Math.max(1, Math.round(REACH_METERS / track.metresPerStep));

  const strokes = useMemo(
    () =>
      rows === null
        ? delta === null
          ? []
          : strokesOfTime(lossStrengths(delta), track.end)
        : lap === null
          ? []
          : strokesOfRows(laps, rows, lap),
    [rows, delta, lap, laps, track],
  );
  const numbers = useMemo(() => {
    const step = rows?.rows.find((key) => laps.rows.find((row) => row.key === key)?.step === true);
    if (step !== undefined) {
      return lap === null ? [] : numbersOf(lap.values[step]!);
    }

    return (corners ?? [])
      .filter(({ corner }) => corner > 0)
      .map(({ corner, part }) => ({ at: sharpestIn(outline, part, reach), text: String(corner) }));
  }, [rows, laps, lap, corners, outline, reach]);

  const marked = useMemo(
    () =>
      (moments?.stretches ?? []).map(([from, to]): Part => {
        const start = Math.min(track.end - 1, Math.floor(from * track.end));
        return [start, Math.min(track.end, Math.max(start + 1, Math.ceil(to * track.end)))];
      }),
    [moments, track],
  );

  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawTrackMap(g, width, height, colours(g.canvas), {
          outline,
          strokes,
          numbers,
          marked,
          part,
          reach,
        }),
      [outline, strokes, numbers, marked, part, reach],
    ),
  );
  const pointer = usePointer(props);

  useEffect(() => {
    const element = canvas.current!;
    // A finger on the track marks it, also straight up and down. Beside it, it moves the page.
    const hold = (event: TouchEvent) => {
      const [touch] = event.touches;
      const { left, top } = element.getBoundingClientRect();
      const placed = placedOn(outline, element.clientWidth, element.clientHeight);
      if (event.touches.length > 1 || touch === undefined || placed === null) {
        return;
      }

      const closest = closestTo(
        placed,
        [touch.clientX - left, touch.clientY - top],
        [0, track.end],
      );
      if (closest !== null && closest.distance <= CLOSE) {
        event.preventDefault();
      }
    };
    element.addEventListener('touchstart', hold, { passive: false });

    return () => element.removeEventListener('touchstart', hold);
  }, [canvas, outline, track]);

  return (
    <>
      <canvas ref={canvas} aria-hidden="true" {...pointer} />
      <MapCursor outline={outline} cursor={cursor} />
    </>
  );
}

/** Alone, so that moving it does not draw the circuit again. */
function MapCursor({ outline, cursor }: { outline: Outline; cursor: Cursor }) {
  const at = useCursor(cursor);
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawMapCursor(g, width, height, colours(g.canvas), outline, at),
      [outline, at],
    ),
  );

  return <canvas ref={canvas} className="track-map__cursor" aria-hidden="true" />;
}

interface Drag {
  /** Another finger does nothing. */
  readonly pointer: number;
  readonly anchor: number;
  readonly pressed: readonly [number, number];
  /** Goes on below zero or past the end when the pointer goes over the line. */
  last: number;
  moved: boolean;
}

/** What the mouse and a finger do on the map. The keyboard does the same on the traces. */
function usePointer({
  track,
  outline,
  losses,
  cursor,
  onPart,
  onPartDone,
  onLoss,
}: Pick<
  PlotProps,
  'track' | 'outline' | 'losses' | 'cursor' | 'onPart' | 'onPartDone' | 'onLoss'
>) {
  const drag = useRef<Drag | null>(null);

  const whole: Part = [0, track.end];
  const pointOf = ({ currentTarget: canvas, clientX, clientY }: PointerEvent<HTMLElement>) => {
    const box = canvas.getBoundingClientRect();
    return [
      ((clientX - box.left) / box.width) * canvas.clientWidth,
      ((clientY - box.top) / box.height) * canvas.clientHeight,
    ] as const;
  };
  const find = (event: PointerEvent<HTMLElement>, part: Part) => {
    const { clientWidth, clientHeight } = event.currentTarget;
    const placed = placedOn(outline, clientWidth, clientHeight);
    return placed && closestTo(placed, pointOf(event), part);
  };
  const onTrack = (event: PointerEvent<HTMLElement>): number | null => {
    const closest = find(event, whole);
    return closest !== null && closest.distance <= CLOSE ? closest.at : null;
  };
  const isOther = ({ pointerId }: PointerEvent) =>
    drag.current !== null && drag.current.pointer !== pointerId;
  const stop = () => {
    const wasMoved = drag.current?.moved === true;
    drag.current = null;
    if (wasMoved) {
      onPartDone();
    }
    return wasMoved;
  };

  return {
    onPointerDown: (event: PointerEvent<HTMLElement>) => {
      const at = event.button === 0 && drag.current === null ? onTrack(event) : null;
      if (at !== null) {
        drag.current = {
          pointer: event.pointerId,
          anchor: at,
          pressed: pointOf(event),
          last: at,
          moved: false,
        };
        event.currentTarget.setPointerCapture(event.pointerId);
      }
    },
    onPointerMove: (event: PointerEvent<HTMLElement>) => {
      if (isOther(event)) {
        return;
      }

      if (drag.current === null) {
        cursor.set(onTrack(event));
        return;
      }

      const { current } = drag;
      const [left, top] = pointOf(event);
      current.moved ||= Math.hypot(left - current.pressed[0], top - current.pressed[1]) >= DRAG;
      const jump = Math.round(track.end * JUMP);
      const at = find(event, [current.last - jump, current.last + jump])?.at;
      // Once around is as far as it goes.
      if (!current.moved || at === undefined || Math.abs(at - current.anchor) > track.end) {
        return;
      }

      current.last = at;
      cursor.set(onLap(at, track.end));
      const next = partBetween(current.anchor, at, track.end);
      if (next !== null) {
        onPart(next);
      }
    },
    onPointerUp: (event: PointerEvent<HTMLElement>) => {
      const { current } = drag;
      if (current === null || isOther(event)) {
        return;
      }

      if (stop()) {
        return;
      }

      const at = current.anchor;
      cursor.set(at);
      const hit = losses.find((loss) => at >= loss.from && at <= loss.to);
      if (hit !== undefined) {
        onLoss(hit);
      }
    },
    onPointerCancel: (event: PointerEvent<HTMLElement>) => {
      if (!isOther(event)) {
        stop();
      }
    },
    onPointerLeave: (event: PointerEvent<HTMLElement>) => {
      // A finger that is lifted has also left, and its cursor is still wanted.
      if (drag.current === null && event.pointerType === 'mouse') {
        cursor.set(null);
      }
    },
  };
}
