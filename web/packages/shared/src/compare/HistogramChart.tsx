import { useCallback, useMemo } from 'react';
import { formatNumber } from '../format/format';
import { drawHistogram, histogramScale, type HistogramDrawing } from './drawHistogram';
import {
  binsFor,
  inOrder,
  insideOf,
  middleOf,
  sharesBetween,
  sharesOf,
  type Bins,
} from './histogram';
import { Marking } from './Marking';
import { isCalculated, useMarks, useReadings } from './SampledView';
import type { Distribution, IsMoment, LapReading, TraceRow } from './simLaps';
import { colours, useCanvas } from './useCanvas';

/** One row of one lap: the values of these samples, in order. */
function valuesOf({ key }: TraceRow, reading: LapReading, isChosen: IsMoment): Float64Array {
  const values = reading.lines[key] ?? reading.steps[key] ?? [];

  return inOrder(Float64Array.from(values).filter((_, at) => isChosen(at)));
}

/** A little over the highest bin, so that its top can be seen. */
const ROOM = 1.05;

function useHistograms({ rows, reader, limits }: Distribution) {
  const readings = useReadings(reader);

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
    const isRecorded = (row: TraceRow, reading: LapReading | null) =>
      reading !== null && valuesOf(row, reading, insideOf(reading, null)).length > 0;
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
          ? [formatNumber(middleOf(sorted), decimals)]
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
        missing: each.lap.length > 0 ? null : whyNone(isRecorded(each.row, lap)),
        lap: numbers(each.lap, each.row),
        reference: numbers(each.reference, each.row),
        drawing: { bins, ...shares[i]!, highest, ...(limits && { limits }) },
      })),
    };
  }, [readings, rows, limits]);
}

/** How much of the lap is marked, in every bin of every row. Null when nothing is. */
function useMarkedShares({ rows, reader }: Distribution, bins: Bins | null) {
  const { lap } = useReadings(reader);
  const { marks } = useMarks();

  return useMemo(
    () =>
      bins === null || marks === null
        ? null
        : rows.map((row) => {
            const all = valuesOf(row, lap, lap.isCounted).length;
            const chosen = valuesOf(row, lap, (at) => marks[at] === 1 && lap.isCounted(at));
            return all === 0 ? null : sharesOf(chosen, bins, all);
          }),
    [rows, lap, marks, bins],
  );
}

type Unmarked = Omit<HistogramDrawing, 'marked'>;

/** How often each value came, on both laps. */
export function Histogram({ distribution }: { distribution: Distribution }) {
  const found = useHistograms(distribution);
  const marked = useMarkedShares(distribution, typeof found === 'string' ? null : found.bins);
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
          <section key={row.key} aria-label={rows.length > 1 ? row.name : undefined}>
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
              {missing === null && (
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
          </section>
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
