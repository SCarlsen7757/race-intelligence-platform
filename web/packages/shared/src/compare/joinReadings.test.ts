import { expect, it } from 'vitest';
import { joinReadings, type Reading } from './joinReadings';

const reading = (over: Partial<Reading>): Reading => ({
  lines: {},
  steps: {},
  isInLap: () => true,
  isCounted: () => true,
  ...over,
});

it('has the samples of every lap, each with what was said of it', () => {
  const joined = joinReadings([
    {
      count: 2,
      reading: reading({
        lines: { speed: [1, 2] },
        steps: { gear: [3, 4] },
        isInLap: (at) => at === 1,
        isCounted: () => false,
      }),
    },
    { count: 0, reading: reading({ lines: { speed: [] } }) },
    {
      count: 3,
      reading: reading({
        lines: { speed: [5, 6, 7], slip: [8, 9, 10] },
        calculated: ['slip'],
        isCounted: (at) => at > 0,
      }),
    },
  ]);
  const met = (is: Reading['isInLap']) => [0, 1, 2, 3, 4, 5].filter(is);

  expect([...(joined.lines.speed as Float64Array)]).toEqual([1, 2, 5, 6, 7]);
  // What only one of them has is unknown on the others.
  expect([...(joined.lines.slip as Float64Array)]).toEqual([NaN, NaN, 8, 9, 10]);
  expect([...(joined.steps.gear as Float64Array)]).toEqual([3, 4, NaN, NaN, NaN]);
  expect(joined.calculated).toEqual(['slip']);
  expect(met(joined.isInLap)).toEqual([1, 2, 3, 4]);
  expect(met(joined.isCounted)).toEqual([3, 4]);
});
