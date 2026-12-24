import type {
  Distribution,
  SimLaps,
  TraceReader,
  TraceSet,
} from '@race-intelligence/shared/compare/simLaps.ts';
import { column } from './panes';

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
        column(1 / 3, { 'histogram-suspensionSpeed': 0.5, 'histogram-rideHeight': 0.5 }),
        column(1 / 3, { 'histogram-tyreLoadNewtons': 0.5, 'histogram-camber': 0.5 }),
        column(1 / 3, {
          'histogram-tyreTemperature': 0.5,
          'histogram-speed': 0.25,
          'histogram-engineSpeed': 0.25,
        }),
      ],
    },
  };
}
