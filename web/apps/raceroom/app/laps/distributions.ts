import type {
  Distribution,
  SimLaps,
  TraceReader,
  TraceSet,
} from '@race-intelligence/shared/compare/simLaps.ts';

/** Slower than this the driver and the road move the car, and faster the bumps and the kerbs do. */
const FAST_DAMPER = 50;

const DAMPERS: Pick<Distribution, 'limits' | 'about'> = {
  limits: [-FAST_DAMPER, 0, FAST_DAMPER],
  about: `The four numbers are percentages of the time: fast rebound, slow rebound, slow bump and fast bump. The lines in the chart are between them, at ${FAST_DAMPER} mm/s and at zero.`,
};

/** Everything that has a trace of its own can also be counted. `readerOf` is for the rows that every lap has. */
export function distributionsOf(
  singles: readonly TraceSet[],
  readerOf: (row: string) => TraceReader,
): SimLaps['distributions'] {
  return {
    charts: singles.map((set): Distribution => ({
      id: set.id.replace('only-', 'histogram-'),
      name: set.name,
      rows: set.rows,
      reader: set.reader ?? readerOf(set.rows[0]!.key),
      ...(set.id === 'only-suspensionSpeed' && DAMPERS),
    })),
    pane: {
      split: 'row',
      parts: [
        column('suspensionSpeed', 'rideHeight'),
        column('tyreLoadNewtons', 'camber'),
        {
          size: 1 / 3,
          pane: {
            split: 'column',
            parts: [
              { size: 0.5, pane: { chart: 'histogram-tyreTemperature' } },
              { size: 0.25, pane: { chart: 'histogram-speed' } },
              { size: 0.25, pane: { chart: 'histogram-engineSpeed' } },
            ],
          },
        },
      ],
    },
  };
}

const column = (...charts: readonly string[]) => ({
  size: 1 / 3,
  pane: {
    split: 'column' as const,
    parts: charts.map((chart) => ({
      size: 1 / charts.length,
      pane: { chart: `histogram-${chart}` },
    })),
  },
});
