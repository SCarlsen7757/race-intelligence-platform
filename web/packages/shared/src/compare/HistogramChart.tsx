import { useCallback, useMemo } from 'react';
import { formatValue } from '../format/format';
import { drawHistogram, histogramScale, type HistogramDrawing } from './drawHistogram';
import {
  binsFor,
  inOrder,
  middleOf,
  seriesOf,
  sharesBetween,
  sharesOf,
  type Bins,
} from './histogram';
import { Marking } from './Marking';
import { isCalculated, useMarks, useReadings } from './SampledView';
import type { Distribution, IsMoment, TraceRow } from './simLaps';
import type { Reading } from './joinReadings';
import { colours, useCanvas } from './useCanvas';

/** One row of one lap: the values of these samples, in order. */
function valuesOf({ key }: TraceRow, reading: Reading, isChosen: IsMoment): Float64Array {
  return inOrder(Float64Array.from(seriesOf(reading, key)).filter((_, at) => isChosen(at)));
}

/** A little over the highest bin, so that its top can be seen. */
const ROOM = 1.05;

type Readings = ReturnType<typeof useReadings>;

function useHistograms({ rows, limits }: Distribution, readings: Readings) {
  return useMemo(() => {
    const { lap, reference, whyNone } = readings;
    const all = rows.map((row) => ({
      row,
      lap: valuesOf(row, lap, lap.isCounted),
      reference: reference && valuesOf(row, reference, reference.isCounted),
    }));
    const bins = binsFor(
      rows[0]!,
      all.flatMap((each) => [each.lap, ...(each.reference === null ? [] : [each.reference])]),
    );
    const isRecorded = (row: TraceRow, reading: Reading | null) =>
      reading !== null && valuesOf(row, reading, reading.isInLap).length > 0;
    if (bins === null) {
      return whyNone(rows.some((row) => isRecorded(row, lap) || isRecorded(row, reference)));
    }

    const share = (sorted: Float64Array | null) =>
      sorted === null || sorted.length === 0 ? null : sharesOf(sorted, bins);
    const shares = all.map((each) => ({ lap: share(each.lap), reference: share(each.reference) }));
    const highest =
      Math.max(...shares.flatMap((each) => [...(each.lap ?? []), ...(each.reference ?? [])])) *
        ROOM || 1;
    const numbers = (sorted: Float64Array | null, { decimals = 0 }: TraceRow): readonly string[] =>
      sorted === null || sorted.length === 0
        ? []
        : limits === undefined
          ? [formatValue(middleOf(sorted), decimals)]
          : sharesBetween(sorted, limits).map((percent) => percent.toFixed(0));

    return {
      bins,
      scaleOf: (_: number, height: number) => histogramScale(height, bins),
      isCalculated: isCalculated(
        readings,
        rows.map(({ key }) => key),
      ),
      rows: all.map((each, i) => ({
        row: each.row,
        count: each.lap.length,
        missing: each.lap.length > 0 ? null : whyNone(isRecorded(each.row, lap)),
        lap: numbers(each.lap, each.row),
        reference: numbers(each.reference, each.row),
        drawing: { bins, ...shares[i]!, highest, ...(limits && { limits }) },
      })),
    };
  }, [readings, rows, limits]);
}

interface Counted {
  readonly row: TraceRow;
  /** How many values it has. */
  readonly count: number;
}

/** How much of the lap is marked, in every bin of every row. Null when nothing is. */
function useMarkedShares(
  { lap }: Readings,
  found: { readonly bins: Bins; readonly rows: readonly Counted[] } | null,
) {
  const { marks } = useMarks();

  return useMemo(
    () =>
      found === null || marks === null
        ? null
        : found.rows.map(({ row, count }) => {
            const chosen = valuesOf(row, lap, (at) => marks[at] === 1 && lap.isCounted(at));
            return count === 0 ? null : sharesOf(chosen, found.bins, count);
          }),
    [found, lap, marks],
  );
}

type Unmarked = Omit<HistogramDrawing, 'marked'>;

/** How often each value came, on both laps. */
export function Histogram({ distribution }: { distribution: Distribution }) {
  const readings = useReadings(distribution.reader);
  const found = useHistograms(distribution, readings);
  const { canMark } = useMarks();
  const marked = useMarkedShares(readings, typeof found === 'string' ? null : found);
  const { id, name, rows } = distribution;
  if (typeof found === 'string') {
    return (
      <p className="pane__missing">
        <b>{name}</b> {found}
      </p>
    );
  }

  return (
    <div className="histogram">
      <h2>
        {name} <small>{rows[0]!.unit}</small>
        {found.isCalculated && <small> Calculated</small>}
      </h2>
      <div className="histogram__rows" data-many={rows.length > 1}>
        {found.rows.map(({ row, missing, lap, reference, drawing }, i) => (
          <div key={row.key} {...(rows.length > 1 && { role: 'group', 'aria-label': row.name })}>
            <p>
              {rows.length > 1 && <span>{row.name.split(' ').at(-1)}</span>}
              {missing === null ? <b>{lap.join('\u2002')}</b> : <small>{missing}</small>}
              {reference.length > 0 && (
                <small>
                  <span className="visually-hidden">Reference </span>
                  {reference.join('\u2002')}
                </small>
              )}
            </p>
            <div className="histogram__plot">
              <HistogramCanvas drawing={drawing} marked={marked?.[i] ?? null} />
              {missing === null && canMark && (
                <Marking
                  chart={id}
                  index={i}
                  name={rows.length > 1 ? row.name : name}
                  x={{ name, unit: rows[0]!.unit }}
                  bins={found.bins.count}
                  scaleOf={found.scaleOf}
                />
              )}
            </div>
          </div>
        ))}
      </div>
    </div>
  );
}

function HistogramCanvas({ drawing, marked }: { drawing: Unmarked; marked: Float64Array | null }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawHistogram(g, width, height, colours(g.canvas), { ...drawing, marked }),
      [drawing, marked],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}
