import { useCallback, useMemo } from 'react';
import { formatNumber } from '../format/format';
import type { Part } from './comparison';
import { drawHistogram, type HistogramDrawing } from './drawHistogram';
import { binsFor, inOrder, insideOf, middleOf, sharesBetween, sharesOf } from './histogram';
import { isCalculated, useReadings } from './SampledView';
import type { Distribution, LapReading, TraceRow } from './simLaps';
import { colours, useCanvas } from './useCanvas';

/** One row of one lap: the values in the chosen part, in order. */
function valuesOf({ key }: TraceRow, reading: LapReading, part: Part | null): Float64Array {
  const values = reading.lines[key] ?? reading.steps[key] ?? [];
  const isInside = insideOf(reading, part);

  return inOrder(Float64Array.from(values).filter((_, at) => isInside(at)));
}

/** A little over the highest bin, so that its top can be seen. */
const ROOM = 1.05;

function useHistograms({ rows, reader, limits }: Distribution) {
  const readings = useReadings(reader);

  return useMemo(() => {
    const { lap, reference, part } = readings;
    const all = rows.map((row) => ({
      row,
      lap: valuesOf(row, lap, part),
      reference: reference && valuesOf(row, reference, part),
    }));
    const bins = binsFor(
      rows[0]!,
      all.flatMap((each) => [each.lap, ...(each.reference === null ? [] : [each.reference])]),
    );
    if (bins === null) {
      return null;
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
      isCalculated: isCalculated(
        readings,
        rows.map(({ key }) => key),
      ),
      rows: all.map((each, i) => ({
        row: each.row,
        lap: numbers(each.lap, each.row),
        reference: numbers(each.reference, each.row),
        drawing: { bins, ...shares[i]!, highest, ...(limits && { limits }) },
      })),
    };
  }, [readings, rows, limits]);
}

/** How often each value came, on both laps. */
export function Histogram({ distribution }: { distribution: Distribution }) {
  const found = useHistograms(distribution);
  const { name, rows } = distribution;
  if (found === null) {
    return (
      <p className="pane__missing">
        <b>{name}</b> Not recorded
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
        {found.rows.map(({ row, lap, reference, drawing }) => (
          <section key={row.key} aria-label={rows.length > 1 ? row.name : undefined}>
            <p>
              {rows.length > 1 && <span>{row.name.split(' ').at(-1)}</span>}
              {lap.length === 0 ? <small>Not recorded</small> : <b>{lap.join('\u2002')}</b>}
              {reference.length > 0 && (
                <small>
                  <span className="visually-hidden">Reference </span>
                  {reference.join('\u2002')}
                </small>
              )}
            </p>
            <HistogramCanvas drawing={drawing} />
          </section>
        ))}
      </div>
    </div>
  );
}

function HistogramCanvas({ drawing }: { drawing: HistogramDrawing }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawHistogram(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}
