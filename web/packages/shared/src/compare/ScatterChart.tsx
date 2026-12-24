import { useCallback, useMemo } from 'react';
import { drawScatter, type ScatterDrawing } from './drawScatter';
import { middleLine, pointsOf, rangeOf, reachLine, type Points } from './relation';
import { isCalculated, useReadings } from './SampledView';
import type { Relation } from './simLaps';
import { colours, useCanvas } from './useCanvas';

function useScatter({ plots, reader, x, y, line }: Relation) {
  const readings = useReadings(reader);

  return useMemo(() => {
    const { lap, reference, part } = readings;
    const all = plots.map((plot) => ({
      name: plot.name,
      lap: pointsOf(lap, plot, part),
      reference: reference && pointsOf(reference, plot, part),
    }));
    const every = all.flatMap((plot) => [plot.lap, ...(plot.reference ? [plot.reference] : [])]);
    const across = rangeOf(
      x,
      every.map((points) => points.x),
    );
    const up = rangeOf(
      y,
      every.map((points) => points.y),
    );
    if (across === null || up === null) {
      const isElsewhere = plots.some((plot) =>
        [lap, reference].some((reading) => reading && pointsOf(reading, plot, null).x.length > 0),
      );
      return isElsewhere ? 'elsewhere' : 'missing';
    }

    const lineOf = (points: Points) =>
      line === 'middle' ? middleLine(points, across) : reachLine(points);

    return {
      isCalculated: isCalculated(
        readings,
        plots.flatMap((plot) => [plot.x, plot.y]),
      ),
      plots: all.map((plot) => ({
        name: plot.name,
        isEmpty: plot.lap.x.length === 0,
        drawing: {
          points: plot.lap,
          lap: lineOf(plot.lap),
          reference: plot.reference && lineOf(plot.reference),
          x: across,
          y: up,
          even: line === 'reach',
        },
      })),
    };
  }, [readings, plots, x, y, line]);
}

/** One value against another, on both laps. */
export function Scatter({ relation }: { relation: Relation }) {
  const found = useScatter(relation);
  const { name, x, y } = relation;
  if (typeof found === 'string') {
    return (
      <p className="pane__missing">
        <b>{name}</b> {found === 'missing' ? 'Not recorded' : 'Not in this part'}
      </p>
    );
  }

  const isMany = found.plots.length > 1;

  return (
    <div className="histogram">
      <h2>
        {name} <small>{y.unit}</small>
        {found.isCalculated && <small> Calculated</small>}
      </h2>
      <div className="histogram__rows" data-many={isMany} data-round={relation.line === 'reach'}>
        {found.plots.map((plot) => (
          <section key={plot.name} aria-label={isMany ? plot.name : undefined}>
            {(isMany || plot.isEmpty) && (
              <p>
                {isMany && <span>{plot.name}</span>}
                {plot.isEmpty && <small>Not on this lap</small>}
              </p>
            )}
            <ScatterCanvas drawing={plot.drawing} />
          </section>
        ))}
      </div>
      <p className="histogram__across">
        <small>
          {x.name} {x.unit}
        </small>
      </p>
    </div>
  );
}

function ScatterCanvas({ drawing }: { drawing: ScatterDrawing }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawScatter(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}
