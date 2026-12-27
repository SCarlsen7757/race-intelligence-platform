import { expect, it } from 'vitest';
import { conditionOn } from '@race-intelligence/shared/compare/moments.ts';
import { STORED_LAPS } from './storedLaps';

it('tells what the driver does with the pedals, and nothing without them', () => {
  const samples = {
    lapNumber: 1,
    sampleCount: 6,
    channels: {
      simulationTime: [0, 1, 2, 3, 4, 5],
      trackPositionFraction: [0, 0.1, 0.2, 0.3, 0.4, 0.5],
      brake: [1, 0, 0, 0.02, null, 0.1],
      throttle: [0, 0.6, 1, 0.02, null, 0.1],
    },
  };
  const met = Object.fromEntries(
    STORED_LAPS.conditions.map((condition) => [
      condition.id,
      [0, 1, 2, 3, 4, 5].filter(conditionOn(condition, samples)),
    ]),
  );

  expect(met).toEqual({
    braking: [0, 5],
    accelerating: [1, 2],
    'full-throttle': [2],
    rolling: [3],
    'both-pedals': [5],
  });
});
