import { useCallback, useMemo } from 'react';
import type { Part } from './comparison';
import { drawScatter, type ScatterDrawing } from './drawScatter';
import { including, middleLine, pointsOf, rangeOf, reachLine, type Points } from './relation';
import { isCalculated, useReadings } from './SampledView';
import type { LapReading, Relation } from './simLaps';
import { colours, useCanvas } from './useCanvas';

/** Why there is nothing on these laps. A pedal that was not recorded is not one that was never pressed. */
function whyEmpty(
  laps: readonly (LapReading | null)[],
  plots: Relation['plots'],
  part: Part | null,
  when: Relation['when'],
): string {
  const anyValue = when && { ...when, above: -Infinity };
  const isRecorded = plots.some((plot) =>
    laps.some((lap) => lap !== null && pointsOf(lap, plot, null, anyValue).x.length > 0),
  );

  return !isRecorded ? 'Not recorded' : part === null ? 'Not on this lap' : 'Not in this part';
}

function useScatter({ plots, reader, x, y, line, when }: Relation) {
  const readings = useReadings(reader);

  return useMemo(() => {
    const { lap, reference, part } = readings;
    const all = plots.map((plot) => ({
      name: plot.name,
      lap: pointsOf(lap, plot, part, when),
      reference: reference && pointsOf(reference, plot, part, when),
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
      return whyEmpty([lap, reference], plots, part, when);
    }

    const lineOf = (points: Points) =>
      line === 'middle' ? middleLine(points, across) : reachLine(points);
    const lines = all.map((plot) => ({
      lap: lineOf(plot.lap),
      reference: plot.reference && lineOf(plot.reference),
    }));
    const places = lines.flatMap((both) => [...both.lap, ...(both.reference ?? [])]);
    const scale = {
      x: including(
        across,
        places.map(([along]) => along),
      ),
      y: including(
        up,
        places.map(([, high]) => high),
      ),
      even: line === 'reach',
    };

    return {
      isCalculated: isCalculated(
        readings,
        plots.flatMap((plot) => [plot.x, plot.y]),
      ),
      plots: all.map((plot, i) => ({
        name: plot.name,
        missing: plot.lap.x.length > 0 ? null : whyEmpty([lap], [plots[i]!], part, when),
        drawing: { points: plot.lap, ...lines[i]!, ...scale },
      })),
    };
  }, [readings, plots, x, y, line, when]);
}

/** One value against another, on both laps. */
export function Scatter({ relation }: { relation: Relation }) {
  const found = useScatter(relation);
  const { name, x, y } = relation;
  if (typeof found === 'string') {
    return (
      <p className="pane__missing">
        <b>{name}</b> {found}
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
            {(isMany || plot.missing !== null) && (
              <p>
                {isMany && <span>{plot.name}</span>}
                {plot.missing !== null && <small>{plot.missing}</small>}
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
