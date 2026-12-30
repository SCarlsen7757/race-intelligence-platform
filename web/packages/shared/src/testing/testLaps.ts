import type { SimLaps } from '../compare/simLaps';
import type { StoredLapSamples } from '../history/contracts';
import { drive, type DrivenLap } from './drive';

const numbers = (values: readonly unknown[] | undefined, count: number) =>
  Float64Array.from({ length: count }, (_, i) => {
    const value = values?.[i];
    return typeof value === 'number' ? value : Number.NaN;
  });

/** A simulator with one channel, `effort`, which is the share of the lap driven, and one number about it. */
export const TEST_LAPS: SimLaps = {
  channels: ['clock', 'place', 'effort'],
  timing: ['clock', 'place'],
  read: (columns, count) => ({
    time: numbers(columns.clock, count),
    fraction: numbers(columns.place, count),
    lines: { effort: numbers(columns.effort, count) },
    steps: {},
  }),
  rows: [
    {
      key: 'effort',
      name: 'Effort',
      unit: 'N',
      height: 50,
      colour: '--ink',
      about: 'How hard it is.',
    },
  ],
  sets: [],
  singles: [],
  recent: { name: 'Work', rows: ['effort'] },
  distributions: { charts: [], pane: { chart: '' } },
  relations: { charts: [], pane: { chart: '' } },
  conditions: [],
  measures: [
    {
      name: 'Effort at the end',
      unit: 'N',
      decimals: 0,
      about: 'Taken where the part ends.',
      of: (lap, _from, to) => lap.values.effort![to]!,
    },
    {
      name: 'Middle',
      unit: '',
      decimals: 0,
      place: true,
      about: 'Half way.',
      of: (_lap, from, to) => (from + to) / 2,
    },
  ],
  sectors: () => [500],
  corners: () => [],
};

export const driveTestLaps = (laps: readonly DrivenLap[]): StoredLapSamples[] =>
  drive(laps, (clock, place) => ({ clock, place, effort: place * 100 }));
