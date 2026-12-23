import { describe, expect, it } from 'vitest';
import { deltaRange } from './drawTrace';
import { extent, ticks } from './scale';

describe('the numbers on an axis', () => {
  it.each([
    [0, 100, 40, [0, 50, 100]],
    [-0.07, 0.62, 0.15, [0, 0.2, 0.4, 0.6]],
    [61, 243, 26, [100, 150, 200]],
    [0.75, 6.25, 2.4, [5]],
    [0, 3934.6, 437, [0, 500, 1000, 1500, 2000, 2500, 3000, 3500]],
  ])('are round between %f and %f', (low, high, step, expected) => {
    expect(ticks(low, high, step)).toEqual(expected);
  });
});

describe('the scale of a row', () => {
  it('fits every lap, and skips what is missing', () => {
    expect(
      extent(
        [
          [Number.NaN, 3, 1],
          [2, 5, 9],
        ],
        0,
        1,
      ),
    ).toEqual([2, 5]);
    expect(extent([[Number.NaN]], 0, 0)).toBeNull();
  });

  it('of the time lost always has zero, and never makes noise look large', () => {
    const [low, high] = deltaRange([0.001, 0.002], [0, 1]);

    expect(low).toBeLessThan(0);
    expect(high - low).toBeGreaterThan(0.03);
  });
});
