import { describe, expect, it } from 'vitest';
import { deltaRange } from './drawTrace';
import { extent, placeNumbers, scaleTicks, ticks } from './scale';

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

describe('a scale', () => {
  it('has more than one number, however little room there is', () => {
    expect(ticks(-1.7, 1.7, 1.1)).toEqual([0]);
    expect(scaleTicks(-1.7, 1.7, 1.1)).toEqual([-1, 0, 1]);
    expect(scaleTicks(12, 58, 30)).toEqual([20, 40]);
    expect(scaleTicks(0, 100, 50)).toEqual([0, 50, 100]);
  });

  it('is never looked for where there is nothing', () => {
    expect(scaleTicks(3, 3, 1)).toEqual([3]);
  });
});

describe('the numbers beside the lines', () => {
  it('are below them, and are left out where there is no room', () => {
    expect(placeNumbers([90, 50, 10], 100)).toEqual([null, 58, 18]);
  });

  it('are above them where only one could be below', () => {
    expect(placeNumbers([45, 10], 50)).toEqual([37, 18]);
  });

  it('are never over each other or outside, however low the chart is', () => {
    expect(placeNumbers([17, 9, 1], 18)).toEqual([null, null, 9]);
    expect(placeNumbers([4], 8)).toEqual([null]);
  });
});
