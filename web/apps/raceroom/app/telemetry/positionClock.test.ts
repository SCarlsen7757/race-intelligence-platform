import { describe, expect, it } from 'vitest';
import { positionTime } from './positionClock';

describe('positionTime', () => {
  it('goes back to the last time the position was updated', () => {
    expect(positionTime(1176.0025)).toBeCloseTo(1176.0025, 9);
    expect(positionTime(1176.02)).toBeCloseTo(1176.0025, 9);
    expect(positionTime(1176.025)).toBeCloseTo(1176.0025, 9);
    expect(positionTime(1176.0275)).toBeCloseTo(1176.0275, 9);
  });

  it('is not misled by rounding', () => {
    expect(positionTime(1176.0025 - 1e-6)).toBeCloseTo(1176.0025, 9);
    expect(positionTime(1176.0275 + 1e-6)).toBeCloseTo(1176.0275, 9);
  });
});
