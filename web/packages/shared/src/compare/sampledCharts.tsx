import type { Chart } from '../layout/catalogue';
import type { SimDefinition } from '../sim/sim';
import { Histogram } from './HistogramChart';
import { Scatter } from './ScatterChart';

const chartsOfSim = new WeakMap<SimDefinition, readonly Chart<unknown>[]>();

const LEAST = { width: 200, height: 120 };
/** The names of the two take a line. */
const LEAST_OF_TWO = { width: 200, height: 150 };
const LEAST_OF_MANY = { width: 260, height: 220 };

/** The simulator's histograms and scatter charts, for a tab. */
export function sampledCharts(sim: SimDefinition): readonly Chart<unknown>[] {
  const known = chartsOfSim.get(sim);
  if (known !== undefined) {
    return known;
  }

  const { distributions, relations } = sim.laps;
  const charts = [
    ...distributions.charts.map((distribution): Chart<unknown> => ({
      id: distribution.id,
      name: distribution.name,
      subject: 'Histograms',
      guide: 'histograms',
      about: distribution.rows[0]!.about,
      least: distribution.rows.length > 1 ? LEAST_OF_MANY : LEAST,
      Component: () => <Histogram distribution={distribution} />,
    })),
    ...relations.charts.map((relation): Chart<unknown> => ({
      id: relation.id,
      name: relation.name,
      subject: 'Scatter',
      guide: 'scatter',
      about: relation.about,
      least: [LEAST, LEAST_OF_TWO][relation.plots.length - 1] ?? LEAST_OF_MANY,
      Component: () => <Scatter relation={relation} />,
    })),
  ];
  chartsOfSim.set(sim, charts);
  return charts;
}
