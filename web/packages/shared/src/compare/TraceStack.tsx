import { useMemo, useRef, type KeyboardEvent, type PointerEvent } from 'react';
import { formatSigned, tone } from '../format/format';
import type { Loss } from '../lap/losses';
import type { Part } from './comparison';
import { useCursor, type Cursor } from './cursor';
import type { Moments } from './moments';
import type { LapTrace, TraceRow } from './simLaps';
import { formatPlace, placeValue, type Track } from './track';
import { Axis, ChannelRow, DeltaRow, MomentsRow, rowRange } from './TraceRows';

interface TraceStackProps {
  track: Track;
  rows: readonly TraceRow[];
  lap: LapTrace;
  lapName: string;
  reference: LapTrace | null;
  referenceName: string | null;
  /** There is to be a reference, also while nothing is known of it yet. */
  comparing: boolean;
  /** Seconds behind the reference. */
  delta: Float64Array | null;
  sectors: readonly number[];
  losses: readonly Loss[];
  /** Null when none are marked. */
  moments: Moments | null;
  part: Part | null;
  view: Part;
  cursor: Cursor;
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

const isRecorded = (values: ArrayLike<number>) =>
  Array.prototype.some.call(values, (value) => !Number.isNaN(value));

/**
 * What to draw of the rows. Those that no lap on screen has are named instead, once for a whole group.
 * While one of the laps is still loading, or could not be loaded, nobody knows, and the row stays.
 */
function useRows(
  rows: readonly TraceRow[],
  lap: LapTrace,
  reference: LapTrace | null,
  comparing: boolean,
): {
  readonly shown: readonly (readonly [TraceRow, readonly [number, number]])[];
  readonly missing: readonly string[];
} {
  return useMemo(() => {
    const laps = comparing ? [lap, reference] : [lap];
    const isMissing = ({ key }: TraceRow) =>
      laps.every((trace) => trace?.values[key] !== undefined && !isRecorded(trace.values[key]));
    const together = (row: TraceRow) =>
      row.group === undefined ? [row] : rows.filter(({ group }) => group === row.group);
    const seriesOf = ({ key }: TraceRow) =>
      laps.map((trace) => trace?.values[key]).filter((values) => values !== undefined);

    return {
      shown: rows
        .filter((row) => !isMissing(row))
        .map((row) => [row, rowRange(row, together(row).flatMap(seriesOf))] as const),
      missing: [
        ...new Set(
          rows
            .filter(isMissing)
            .map((row) => (together(row).every(isMissing) ? (row.group ?? row.name) : row.name)),
        ),
      ],
    };
  }, [rows, lap, reference, comparing]);
}

/** Every row of the lap over one distance axis, with one cursor and one marked part. */
export function TraceStack(props: TraceStackProps) {
  const { track, rows, lap, reference, delta, sectors, losses, part, view } = props;
  const cursor = useCursor(props.cursor);
  const { shown, missing } = useRows(rows, lap, reference, props.comparing);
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
        {props.moments !== null && (
          <MomentsRow moments={props.moments} view={view} end={track.end} />
        )}
        {delta !== null && <DeltaRow delta={delta} at={at} view={view} height={DELTA_HEIGHT} />}
        {shown.map(([row, range]) => (
          <ChannelRow
            key={row.key}
            row={row}
            lap={lap}
            reference={reference}
            at={at}
            view={view}
            height={row.height}
            range={range}
          />
        ))}
        <Marks
          {...props}
          cursor={cursor}
          onCursor={props.cursor.set}
          percent={percent}
          clamp={clamp}
        />
      </div>

      <div className="traces__axis">
        <span className="traces__name" />
        <div className="traces__plot">
          <Axis track={track} view={view} percent={percent} />
        </div>
        <span className="traces__value">{formatPlace(track, at)}</span>
      </div>

      {missing.length > 0 && <p className="traces__missing">Not recorded: {missing.join(', ')}</p>}
    </div>
  );
}

function PartLabel({ seconds, middle }: { seconds: number; middle: number }) {
  const side = middle < 8 ? 'start' : middle > 92 ? 'end' : 'middle';

  return (
    <b
      className={`traces__part-label ${tone(seconds) ?? ''}`}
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

interface Drag {
  /** Another finger does nothing. */
  readonly pointer: number;
  /** On screen, because a place can be wider than what is still a click. */
  readonly pressed: number;
  /** The end that stays where it is while the other one is dragged. */
  readonly anchor: number;
  moved: boolean;
}

interface MarksProps extends Omit<TraceStackProps, 'cursor'> {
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
  const drag = useRef<Drag | null>(null);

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

  const isOther = ({ pointerId }: PointerEvent) =>
    drag.current !== null && drag.current.pointer !== pointerId;
  const down = (event: PointerEvent) => {
    if (event.button === 0 && drag.current === null) {
      const position = positionOf(event);
      drag.current = {
        pointer: event.pointerId,
        pressed: event.clientX,
        anchor: opposite(position) ?? position,
        moved: false,
      };
      surface.current!.setPointerCapture(event.pointerId);
    }
  };
  const move = (event: PointerEvent) => {
    if (isOther(event)) {
      return;
    }

    const { current } = drag;
    const position = positionOf(event);
    onCursor(position);
    if (current === null) {
      surface.current!.style.cursor = opposite(position) === null ? 'crosshair' : 'ew-resize';
      return;
    }

    current.moved ||= Math.abs(event.clientX - current.pressed) >= DRAG;
    if (current.moved) {
      mark(current.anchor, position);
    }
  };
  const up = (event: PointerEvent) => {
    const { current } = drag;
    if (current === null || isOther(event)) {
      return;
    }

    // The last move can be missing.
    move(event);
    drag.current = null;
    if (current.moved) {
      onPartDone();
      return;
    }

    const position = positionOf(event);
    const hit = losses.find((loss) => position >= loss.from && position <= loss.to);
    if (hit !== undefined) {
      onLoss(hit);
    }
  };
  const cancel = (event: PointerEvent) => {
    if (isOther(event)) {
      return;
    }

    if (drag.current?.moved === true) {
      onPartDone();
    }
    drag.current = null;
  };

  const keyDown = (event: KeyboardEvent) => {
    // Ctrl is ours here, for a longer step.
    if (event.altKey || event.metaKey) {
      return;
    }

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
