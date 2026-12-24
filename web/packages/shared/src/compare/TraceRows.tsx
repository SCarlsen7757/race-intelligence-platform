import { memo, useCallback, useMemo, type CSSProperties } from 'react';
import { formatSigned } from '../format/format';
import type { Part } from './comparison';
import { deltaRange, drawTrace, type TraceDrawing } from './drawTrace';
import type { Moments } from './moments';
import { extent, ticks } from './scale';
import type { LapTrace, TraceRow } from './simLaps';
import { placeUnit, placeValue, type Track } from './track';
import { colours, useCanvas } from './useCanvas';

export const tone = (seconds: number) => (seconds > 0 ? 'lost' : 'won');

const text = (value: number | undefined, decimals: number): string =>
  value === undefined || Number.isNaN(value)
    ? 'No data'
    : formatSigned(value, decimals).replace('+', '');

function LostSoFar({ at, delta }: { at: number; delta: Float64Array }) {
  const seconds = delta[at]!;

  return Number.isNaN(seconds) ? (
    <b>No data</b>
  ) : (
    <b className={tone(seconds)}>{formatSigned(seconds, 3)}</b>
  );
}

/** One row with its name to the left and its number to the right. */
export function RowFrame({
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
    <div className="traces__row" style={{ '--height': height } as CSSProperties}>
      <span className="traces__name">
        {name} <small>{unit}</small>
      </span>
      <div className="traces__plot">{children}</div>
      <span className="traces__value">{value}</span>
    </div>
  );
}

/** The time lost, with the number at one place beside it. */
export function DeltaRow({
  delta,
  at,
  view,
  height,
}: {
  delta: Float64Array;
  at: number;
  view: Part;
  height: number;
}) {
  return (
    <RowFrame name="Time lost" unit="s" height={height} value={<LostSoFar at={at} delta={delta} />}>
      <DeltaCanvas delta={delta} view={view} />
    </RowFrame>
  );
}

const MOMENTS_HEIGHT = 22;

/** Where on the lap the marked moments are, and how long they are together. */
export function MomentsRow({
  moments: { stretches, seconds },
  view: [from, to],
  end,
}: {
  moments: Moments;
  view: Part;
  /** The last place of the track. */
  end: number;
}) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) => {
        const x = (share: number) => ((share * end - from) / (to - from)) * width;
        g.fillStyle = colours(g.canvas)('--ink');
        for (const stretch of stretches) {
          const left = x(stretch[0]);
          // Never too short to be seen.
          g.fillRect(left, 5, Math.max(2, x(stretch[1]) - left), height - 10);
        }
      },
      [stretches, from, to, end],
    ),
  );

  return (
    <RowFrame
      name="Moments"
      unit=""
      height={MOMENTS_HEIGHT}
      value={
        <span>
          <b>{seconds.toFixed(1)}</b> s
        </span>
      }
    >
      <canvas ref={canvas} aria-hidden="true" />
    </RowFrame>
  );
}

/** What the lap has, and the other lap under it. Null when there is no such lap, or not yet. */
export function ChannelNumbers({
  now,
  reference,
  decimals = 0,
}: {
  now: number | null | undefined;
  reference: number | null | undefined;
  decimals?: number | undefined;
}) {
  return (
    <>
      <b>{now !== null && text(now, decimals)}</b>
      {reference !== null && <span>{text(reference, decimals)}</span>}
    </>
  );
}

/** One channel, with the numbers at one place beside it. */
export function ChannelRow({
  row,
  lap,
  reference,
  at,
  view,
  height,
  range,
}: {
  row: TraceRow;
  lap: LapTrace;
  reference: LapTrace | null;
  at: number;
  view: Part;
  height: number;
  /** The scale it has together with other rows. Without one it has its own. */
  range?: readonly [number, number] | undefined;
}) {
  const own = lap.values[row.key];
  const other = reference?.values[row.key];
  const isCalculated = [lap, reference].some((trace) => trace?.calculated.includes(row.key));

  return (
    <RowFrame
      name={row.name}
      unit={isCalculated ? `${row.unit}, calculated` : row.unit}
      height={height}
      value={
        <ChannelNumbers
          now={own === undefined ? null : own[at]}
          reference={other === undefined ? null : other[at]}
          decimals={row.decimals}
        />
      }
    >
      <RowCanvas row={row} lap={lap} reference={reference} view={view} range={range} />
    </RowFrame>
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

/** The scale of a row: its own, or one that fits what is given. */
export function rowRange(
  { range, decimals = 0 }: TraceRow,
  series: readonly ArrayLike<number>[],
): readonly [number, number] {
  if (range !== undefined && range !== 'centred') {
    // Without looking at the laps. The moving rows ask in every frame.
    return range;
  }

  const fits = series.map((values) => extent([values], 0, values.length - 1));
  const low = Math.min(...fits.map((fit) => fit?.[0] ?? Infinity));
  const high = Math.max(...fits.map((fit) => fit?.[1] ?? -Infinity));
  const [from, to] = low <= high ? [low, high] : [0, 1];
  // The least that is worth showing is what the numbers beside it can tell.
  const step = 10 ** -decimals;
  const room = Math.max(step, to - from) * ROOM;
  const furthest = Math.max(Math.abs(from), Math.abs(to), step) * (1 + ROOM);

  return range === 'centred' ? [-furthest, furthest] : [from - room, to + room];
}

const RowCanvas = memo(function RowCanvas({
  row,
  lap,
  reference,
  view,
  range,
}: {
  row: TraceRow;
  lap: LapTrace;
  reference: LapTrace | null;
  view: Part;
  range?: readonly [number, number] | undefined;
}) {
  const drawing = useMemo((): TraceDrawing | null => {
    const other = reference?.values[row.key] ?? null;
    // Either lap is worth seeing while the other is not there.
    const values = lap.values[row.key] ?? other?.map(() => Number.NaN);
    if (values === undefined) {
      return null;
    }

    const aid = (trace: LapTrace | null) =>
      row.aid === undefined ? undefined : trace?.values[row.aid];

    return {
      values,
      reference: other,
      view,
      // Of the whole lap, so that zooming in does not change how high anything is.
      range: range ?? rowRange(row, other === null ? [values] : [values, other]),
      colour: row.colour,
      step: row.step ?? false,
      fill: row.fill ?? false,
      aid: aid(lap),
      referenceAid: aid(reference),
    };
  }, [row, lap, reference, view, range]);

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

export function Axis({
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
