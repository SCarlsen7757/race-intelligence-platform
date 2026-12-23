import {
  memo,
  useCallback,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent,
  type PointerEvent,
} from 'react';
import { formatSigned } from '../format/format';
import type { Loss } from '../lap/losses';
import type { Part } from './comparison';
import { deltaRange, drawTrace, type TraceDrawing } from './drawTrace';
import { extent, ticks } from './scale';
import type { LapTrace, TraceRow } from './simLaps';
import { formatPlace, placeUnit, placeValue, type Track } from './track';
import { colours, useCanvas } from './useCanvas';

interface TraceStackProps {
  track: Track;
  rows: readonly TraceRow[];
  lap: LapTrace;
  lapName: string;
  reference: LapTrace | null;
  referenceName: string | null;
  /** Seconds behind the reference. */
  delta: Float64Array | null;
  sectors: readonly number[];
  losses: readonly Loss[];
  part: Part | null;
  view: Part;
  onPart: (part: Part) => void;
  /** The part is final, and not on its way to something else. */
  onPartDone: () => void;
  onLoss: (loss: Loss) => void;
  onZoom: () => void;
  onEscape: () => void;
}

const DELTA_HEIGHT = 124;
/** How close to an edge of the marked part the pointer has to be to move it, in pixels. */
const GRIP = 6;
/** Less than this is a click with an unsteady hand. */
const DRAG = 4;
const KEY_METERS = 10;
const KEY_METERS_FAST = 80;

const tone = (seconds: number) => (seconds > 0 ? 'lost' : 'won');

/** Every row of the lap over one distance axis, with one cursor and one marked part. */
export function TraceStack(props: TraceStackProps) {
  const { track, rows, lap, reference, delta, sectors, losses, part, view } = props;
  const [cursor, setCursor] = useState<number | null>(null);
  const [from, to] = view;
  const percent = (position: number) => ((position - from) / (to - from)) * 100;
  const clamp = (position: number) => Math.min(to, Math.max(from, position));

  const at = cursor ?? (part === null ? track.end : part[1]);
  const lost = part === null || delta === null ? Number.NaN : delta[part[1]]! - delta[part[0]]!;

  return (
    <div className="traces">
      <div className="traces__ruler">
        <span className="traces__name">Sector</span>
        <div className="traces__plot">
          <Sectors sectors={sectors} delta={delta} end={track.end} percent={percent} />
          {losses.map((loss, i) =>
            loss.to <= from || loss.from >= to ? null : (
              <button
                key={loss.from}
                type="button"
                className="traces__loss"
                aria-label={`Loss ${i + 1}, ${formatSigned(loss.seconds, 3)} seconds`}
                style={{
                  left: `${percent(clamp(loss.from))}%`,
                  width: `${percent(clamp(loss.to)) - percent(clamp(loss.from))}%`,
                }}
                onClick={() => props.onLoss(loss)}
              />
            ),
          )}
          {part !== null && !Number.isNaN(lost) && part[1] > from && part[0] < to && (
            <PartLabel seconds={lost} middle={percent(clamp((part[0] + part[1]) / 2))} />
          )}
        </div>
        <span className="traces__value">
          <b>{props.lapName}</b>
          {props.referenceName !== null && <span>{props.referenceName}</span>}
        </span>
      </div>

      <div className="traces__rows">
        {delta !== null && (
          <Row
            name="Time lost"
            unit="s"
            height={DELTA_HEIGHT}
            value={<LostSoFar at={at} delta={delta} />}
          >
            <DeltaCanvas delta={delta} view={view} />
          </Row>
        )}
        {rows.map((row) => (
          <Row
            key={row.key}
            name={row.name}
            unit={row.unit}
            height={row.height}
            value={
              <>
                <b>{whole(lap.values[row.key]?.[at])}</b>
                {reference !== null && <span>{whole(reference.values[row.key]?.[at])}</span>}
              </>
            }
          >
            <RowCanvas row={row} lap={lap} reference={reference} view={view} />
          </Row>
        ))}
        <Marks {...props} cursor={cursor} onCursor={setCursor} percent={percent} clamp={clamp} />
      </div>

      <div className="traces__axis">
        <span className="traces__name" />
        <div className="traces__plot">
          <Axis track={track} view={view} percent={percent} />
        </div>
        <span className="traces__value">{formatPlace(track, at)}</span>
      </div>
    </div>
  );
}

const whole = (value: number | undefined): string =>
  value === undefined || Number.isNaN(value) ? 'No data' : value.toFixed(0).replace('-', '\u2212');

function LostSoFar({ at, delta }: { at: number; delta: Float64Array }) {
  const seconds = delta[at]!;

  return Number.isNaN(seconds) ? (
    <b>No data</b>
  ) : (
    <b className={tone(seconds)}>{formatSigned(seconds, 3)}</b>
  );
}

function PartLabel({ seconds, middle }: { seconds: number; middle: number }) {
  const side = middle < 8 ? 'start' : middle > 92 ? 'end' : 'middle';

  return (
    <b
      className={`traces__part-label ${tone(seconds)}`}
      data-side={side}
      style={{ left: `${middle}%` }}
    >
      {formatSigned(seconds, 3)}
    </b>
  );
}

function Sectors({
  sectors,
  delta,
  end,
  percent,
}: {
  sectors: readonly number[];
  delta: Float64Array | null;
  end: number;
  percent: (position: number) => number;
}) {
  const starts = [0, ...sectors, end];

  return starts.slice(0, -1).map((start, i) => {
    const left = Math.max(0, percent(start));
    const right = Math.min(100, percent(starts[i + 1]!));
    const seconds = delta === null ? Number.NaN : delta[starts[i + 1]!]! - delta[start]!;

    return right <= 0 || left >= 100 ? null : (
      <span
        key={start}
        className="traces__sector"
        style={{ left: `${left}%`, width: `${right - left}%` }}
      >
        {i + 1}
        {!Number.isNaN(seconds) && (
          <span className={tone(seconds)}>{formatSigned(seconds, 3)}</span>
        )}
      </span>
    );
  });
}

function Row({
  name,
  unit,
  height,
  value,
  children,
}: {
  name: string;
  unit: string;
  height: number;
  value: React.ReactNode;
  children: React.ReactNode;
}) {
  return (
    <div className="traces__row">
      <span className="traces__name">
        {name} <small>{unit}</small>
      </span>
      <div className="traces__plot" style={{ height }}>
        {children}
      </div>
      <span className="traces__value">{value}</span>
    </div>
  );
}

const DeltaCanvas = memo(function DeltaCanvas({
  delta,
  view,
}: {
  delta: Float64Array;
  view: Part;
}) {
  return (
    <TraceCanvas
      drawing={useMemo(
        () => ({
          values: delta,
          reference: null,
          view,
          range: deltaRange(delta, view),
          colour: '--ink',
          signed: true,
        }),
        [delta, view],
      )}
    />
  );
});

/** Room above and below a scale that fits the laps. */
const ROOM = 0.06;

const RowCanvas = memo(function RowCanvas({
  row,
  lap,
  reference,
  view,
}: {
  row: TraceRow;
  lap: LapTrace;
  reference: LapTrace | null;
  view: Part;
}) {
  const drawing = useMemo((): TraceDrawing | null => {
    const values = lap.values[row.key];
    const other = reference?.values[row.key] ?? null;
    if (values === undefined) {
      return null;
    }

    // Of the whole lap, so that zooming in does not change how high anything is.
    const found = extent(other === null ? [values] : [values, other], 0, values.length - 1);
    const [low, high] = found ?? [0, 1];
    const room = Math.max(1, high - low) * ROOM;
    const furthest = Math.max(Math.abs(low), Math.abs(high), 1) * (1 + ROOM);
    const aid = (trace: LapTrace | null) =>
      row.aid === undefined ? undefined : trace?.values[row.aid];

    return {
      values,
      reference: other,
      view,
      range:
        row.range === 'centred' ? [-furthest, furthest] : (row.range ?? [low - room, high + room]),
      colour: row.colour,
      step: row.step ?? false,
      fill: row.fill ?? false,
      aid: aid(lap),
      referenceAid: aid(reference),
    };
  }, [row, lap, reference, view]);

  return drawing !== null && <TraceCanvas drawing={drawing} />;
});

function TraceCanvas({ drawing }: { drawing: TraceDrawing }) {
  const canvas = useCanvas(
    useCallback(
      (g, width, height) => drawTrace(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}

function Axis({
  track,
  view: [from, to],
  percent,
}: {
  track: Track;
  view: Part;
  percent: (position: number) => number;
}) {
  const low = placeValue(track, from);
  const high = placeValue(track, to);
  const perUnit = track.end / placeValue(track, track.end);
  // The last label would run into the value beside the axis.
  const labels = ticks(low, high, (high - low) / 9).filter(
    (label) => label < high - (high - low) * 0.03,
  );

  return labels.map((label, i) => (
    <span key={label} style={{ left: `${percent(label * perUnit)}%` }} data-first={i === 0}>
      {label}
      {i === 0 && ` ${placeUnit(track)}`}
    </span>
  ));
}

interface MarksProps extends TraceStackProps {
  cursor: number | null;
  onCursor: (cursor: number | null) => void;
  percent: (position: number) => number;
  clamp: (position: number) => number;
}

/** The cursor and the marked part, and everything the mouse and the keyboard do to them. */
function Marks({
  track,
  delta,
  losses,
  part,
  view: [from, to],
  cursor,
  onCursor,
  percent,
  clamp,
  onPart,
  onPartDone,
  onLoss,
  onZoom,
  onEscape,
}: MarksProps) {
  const surface = useRef<HTMLDivElement>(null);
  /** The end that stays where it is while the other one is dragged. */
  const drag = useRef<{ pressed: number; anchor: number; moved: boolean } | null>(null);

  const positionOf = (event: { clientX: number }) => {
    const box = surface.current!.getBoundingClientRect();
    return Math.round(clamp(from + ((event.clientX - box.left) / box.width) * (to - from)));
  };
  /** The other end, if the pointer is at one that can be dragged. */
  const opposite = (position: number): number | null => {
    const reach = ((to - from) / surface.current!.clientWidth) * GRIP;
    if (part === null) {
      return null;
    }

    return Math.abs(position - part[0]) <= reach
      ? part[1]
      : Math.abs(position - part[1]) <= reach
        ? part[0]
        : null;
  };
  const mark = (anchor: number, position: number) => {
    if (anchor !== position) {
      onPart(anchor < position ? [anchor, position] : [position, anchor]);
    }
  };

  const down = (event: PointerEvent) => {
    if (event.button === 0) {
      const pressed = positionOf(event);
      drag.current = { pressed, anchor: opposite(pressed) ?? pressed, moved: false };
      surface.current!.setPointerCapture(event.pointerId);
    }
  };
  const move = (event: PointerEvent) => {
    const position = positionOf(event);
    onCursor(position);
    if (drag.current === null) {
      surface.current!.style.cursor = opposite(position) === null ? 'crosshair' : 'ew-resize';
      return;
    }

    const width = surface.current!.clientWidth;
    const pixels = (Math.abs(position - drag.current.pressed) / (to - from)) * width;
    if (drag.current.moved || pixels >= DRAG) {
      drag.current.moved = true;
      mark(drag.current.anchor, position);
    }
  };
  const up = (event: PointerEvent) => {
    const { current } = drag;
    drag.current = null;
    if (current === null) {
      return;
    }

    if (current.moved) {
      onPartDone();
      return;
    }

    const position = positionOf(event);
    onCursor(position);
    const hit = losses.find((loss) => position >= loss.from && position <= loss.to);
    if (hit !== undefined) {
      onLoss(hit);
    }
  };
  const cancel = () => {
    if (drag.current?.moved === true) {
      onPartDone();
    }
    drag.current = null;
  };

  const keyDown = (event: KeyboardEvent) => {
    const direction = event.key === 'ArrowLeft' ? -1 : event.key === 'ArrowRight' ? 1 : 0;
    if (direction !== 0) {
      event.preventDefault();
      const meters = event.ctrlKey ? KEY_METERS_FAST : KEY_METERS;
      const start = clamp(cursor ?? part?.[1] ?? from);
      const next = clamp(start + direction * Math.max(1, Math.round(meters / track.metresPerStep)));
      onCursor(next);
      if (event.shiftKey) {
        // As when marking text: from an end the part grows or shrinks, from anywhere else a new one starts.
        const anchor = start === part?.[0] ? part[1] : start === part?.[1] ? part[0] : start;
        mark(anchor, next);
      }
    } else if (event.key === 'Enter') {
      onZoom();
    } else if (event.key === 'Escape') {
      onEscape();
    }
  };

  const at = cursor ?? part?.[1] ?? from;
  const seconds = delta === null ? Number.NaN : delta[at]!;

  return (
    <div
      ref={surface}
      className="traces__marks"
      role="slider"
      tabIndex={0}
      aria-label="Place on the lap"
      aria-valuemin={0}
      aria-valuemax={Math.round(placeValue(track, track.end))}
      aria-valuenow={Math.round(placeValue(track, at))}
      aria-valuetext={`${formatPlace(track, at)}${Number.isNaN(seconds) ? '' : `, ${formatSigned(seconds, 3)} seconds`}`}
      onPointerDown={down}
      onPointerMove={move}
      onPointerUp={up}
      onPointerCancel={cancel}
      onPointerLeave={(event) => {
        // A finger that is lifted has also left, and its cursor is still wanted.
        if (drag.current === null && event.pointerType === 'mouse') {
          onCursor(null);
        }
      }}
      onDoubleClick={onZoom}
      onKeyDown={keyDown}
      onKeyUp={(event) => {
        if (event.key === 'Shift' || event.key.startsWith('Arrow')) {
          onPartDone();
        }
      }}
      onBlur={onPartDone}
    >
      {part !== null && part[1] > from && part[0] < to && (
        <div
          className="traces__part"
          style={{
            left: `${percent(clamp(part[0]))}%`,
            width: `${percent(clamp(part[1])) - percent(clamp(part[0]))}%`,
          }}
        />
      )}
      {cursor !== null && cursor >= from && cursor <= to && (
        <div className="traces__cursor" style={{ left: `${percent(cursor)}%` }} />
      )}
    </div>
  );
}
