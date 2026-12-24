import { describe, expect, it } from 'vitest';
import { toCondition } from './damage';

describe('toCondition', () => {
  /**
   * A channel the simulator did not report is absent, not zero. Reading absence as total damage
   * would tell a race engineer the opposite of the truth twice over: that there is a reading, and
   * that it is the worst possible one.
   */
  it('reads an unreported channel as no reading rather than as total damage', () => {
    expect(toCondition(undefined)).toBeNull();
  });

  /** 1.0 is pristine and 0.0 is broken, keeping the simulator's direction rather than inverting. */
  it('keeps the simulator direction, clamped at pristine', () => {
    expect(toCondition(1)).toBe(1);
    expect(toCondition(0)).toBe(0);
    expect(toCondition(0.5)).toBe(0.5);
    expect(toCondition(1.4)).toBe(1);
  });
});
