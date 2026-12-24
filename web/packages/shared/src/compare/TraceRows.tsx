import { memo, useCallback, useMemo, type CSSProperties } from 'react';
import { formatSigned } from '../format/format';
import type { Part } from './comparison';
import { deltaRange, drawTrace, type TraceDrawing } from './drawTrace';
import { extent, ticks } from './scale';
import type { LapTrace, TraceRow } from './simLaps';
import { placeUnit, placeValue, type Track } from './track';
import { colours, useCanvas } from './useCanvas';

export const tone = (seconds: number) => (seconds > 0 ? 'lost' : 'won');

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
    <Row name="Time lost" unit="s" height={height} value={<LostSoFar at={at} delta={delta} />}>
      <DeltaCanvas delta={delta} view={view} />
    </Row>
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
}: {
  row: TraceRow;
  lap: LapTrace;
  reference: LapTrace | null;
  at: number;
  view: Part;
  height: number;
}) {
  return (
    <Row
      name={row.name}
      unit={row.unit}
      height={height}
      value={
        <>
          <b>{whole(lap.values[row.key]?.[at])}</b>
          {reference !== null && <span>{whole(reference.values[row.key]?.[at])}</span>}
        </>
      }
    >
      <RowCanvas row={row} lap={lap} reference={reference} view={view} />
    </Row>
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
