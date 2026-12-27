import { writeWithin } from './moments';
import { useCallback, useMemo, type ComponentProps } from 'react';
import { drawScatter, scatterScale, type ScatterDrawing } from './drawScatter';
import { insideOf } from './histogram';
import { Marking } from './Marking';
import { including, lineOf, pointsOf, rangeOf, type Points } from './relation';
import { isCalculated, useMarks, useReadings } from './SampledView';
import type { LapReading, Relation } from './simLaps';
import { colours, useCanvas } from './useCanvas';

/** A pedal that was not recorded is not one that was never pressed. */
function isRecorded(
  laps: readonly (LapReading | null)[],
  plots: Relation['plots'],
  when: Relation['when'],
): boolean {
  const anyValue = when && { ...when, above: -Infinity };

  return plots.some((plot) =>
    laps.some(
      (lap) => lap !== null && pointsOf(lap, plot, insideOf(lap, null), anyValue).x.length > 0,
    ),
  );
}

function useScatter({ plots, reader, x, y, line, when }: Relation) {
  const readings = useReadings(reader);

  return useMemo(() => {
    const { lap, whyNone } = readings;
    // Without a line nothing is drawn of it, and then the scale is that of the lap alone.
    const reference = line === 'none' ? null : readings.reference;
    const all = plots.map((plot) => ({
      name: plot.name,
      lap: pointsOf(lap, plot, lap.isCounted, when),
      reference: reference && pointsOf(reference, plot, reference.isCounted, when),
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
      return whyNone(isRecorded([lap, reference], plots, when));
    }

    const lines = all.map((plot) => ({
      lap: lineOf(line, plot.lap, across),
      reference: plot.reference && lineOf(line, plot.reference, across),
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
        missing: plot.lap.x.length > 0 ? null : whyNone(isRecorded([lap], [plots[i]!], when)),
        reference: plot.reference,
        drawing: { points: plot.lap, ...lines[i]!, ...scale },
      })),
    };
  }, [readings, plots, x, y, line, when]);
}

/** One value against another, on both laps. */
export function Scatter({ relation }: { relation: Relation }) {
  const found = useScatter(relation);
  const { marks } = useMarks();
  const { id, name, x, y } = relation;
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
        {found.plots.map((plot, i) => (
          <div key={plot.name} {...(isMany && { role: 'group', 'aria-label': plot.name })}>
            {(isMany || plot.missing !== null) && (
              <p>
                {isMany && <span>{plot.name}</span>}
                {plot.missing !== null && <small>{plot.missing}</small>}
              </p>
            )}
            <div className="histogram__plot">
              <ScatterCanvas drawing={plot.drawing} marks={marks} />
              <p className="visually-hidden">
                {[
                  plot.missing === null && bothInWords(relation, plot.drawing.points),
                  plot.reference !== null &&
                    plot.reference.x.length > 0 &&
                    `Reference: ${bothInWords(relation, plot.reference)}`,
                ]
                  .filter(Boolean)
                  .join('. ')}
              </p>
              {plot.missing === null && (
                <ScatterMarking
                  chart={id}
                  index={i}
                  name={isMany ? `${name}, ${plot.name}` : name}
                  x={x}
                  y={y}
                  drawing={plot.drawing}
                />
              )}
            </div>
          </div>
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

/** The values of the lap on one side of the chart. */
function inWords({ name, unit }: Relation['x'], values: Float64Array): string {
  const [low, high] = values.reduce(
    ([low, high], value) => [Math.min(low, value), Math.max(high, value)],
    [Infinity, -Infinity],
  );
  const write = (value: number) => writeWithin(value, high - low);
  return `${name} from ${write(low)} to ${write(high)} ${unit}`.trim();
}

const bothInWords = ({ x, y }: Pick<Relation, 'x' | 'y'>, points: Points) =>
  `${inWords(x, points.x)}, ${inWords(y, points.y)}`;

type Unmarked = Omit<ScatterDrawing, 'marks'>;

function ScatterMarking({
  drawing,
  ...of
}: Omit<ComponentProps<typeof Marking>, 'scaleOf'> & { drawing: Unmarked }) {
  return (
    <Marking
      {...of}
      scaleOf={useCallback((width, height) => scatterScale(width, height, drawing), [drawing])}
    />
  );
}

function ScatterCanvas({ drawing, marks }: { drawing: Unmarked; marks: Uint8Array | null }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawScatter(g, width, height, colours(g.canvas), { ...drawing, marks }),
      [drawing, marks],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}
