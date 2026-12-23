import { sessionTypeName } from '@race-intelligence/shared/sim/sim.ts';
import { describe, expect, it } from 'vitest';
import { RACEROOM } from './sim';

/**
 * The value is RaceRoom's own raw code. Reading it with another numbering shifts every label by
 * one and reports a race as qualifying, which looks entirely normal on screen.
 */
describe("RaceRoom's session types", () => {
  it.each([
    [0, 'Practice'],
    [1, 'Qualifying'],
    [2, 'Race'],
    [3, 'Warmup'],
    [-1, 'Session'],
    [99, 'Session'],
  ])('names %i as %s', (value, expected) => {
    expect(sessionTypeName(RACEROOM, value)).toBe(expected);
  });

  it('calls the right one a race', () => {
    expect(sessionTypeName(RACEROOM, RACEROOM.raceSessionType)).toBe('Race');
  });
});
