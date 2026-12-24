import { describe, expect as check, it } from 'vitest';
import { expect as expected, finishLap, rangeOf } from './trends';

const samples = (...laps: number[]) => ({
  count: laps.length,
  laps,
  channels: {} as never,
  services: [],
});
const line = (...values: number[]) => ({ laps: values.map((_, i) => i), values });

describe('where a value goes', () => {
  it('is on the last lap when it lasts', () => {
    check(expected(samples(5.5), 0.3, 0.02, 15, 1)).toEqual({
      lap: 15,
      value: check.closeTo(0.49) as number,
      reached: false,
    });
  });

  it('is where it runs out when it does not', () => {
    check(expected(samples(5), 0.5, 0.1, 15, 1)).toEqual({ lap: 10, value: 1, reached: true });
    check(expected(samples(5), 10, -2, 15, 0)).toEqual({ lap: 10, value: 0, reached: true });
  });

  it('is unknown without an end or a rate', () => {
    check(expected(samples(5), 10, null, 15, 0)).toBeNull();
    check(expected(samples(5), 10, -2, null, 0)).toBeNull();
    check(expected(samples(), 10, -2, 15, 0)).toBeNull();
    check(expected(samples(5), Number.NaN, -2, 15, 0)).toBeNull();
  });
});

it('the race ends on a whole lap, also when the car has moved a little since the sample', () => {
  check(finishLap(samples(4.98), 11.0)).toBe(16);
  check(finishLap(samples(4.98), 0)).toBeNull();
  check(finishLap(samples(4.98), null)).toBeNull();
});

describe('the scale', () => {
  it('does not make noise look like news', () => {
    const [low, high] = rangeOf([line(180, 180.2)], { least: 10 });
    check(high - low).toBeCloseTo(10);
    check((high + low) / 2).toBeCloseTo(180.1);
  });

  it('stays inside what is possible, and still has room', () => {
    const [low, high] = rangeOf([line(0.98, 1)], { least: 0.1, within: [0, 1] });
    check(high).toBe(1);
    check(low).toBeCloseTo(0.9);
  });

  it('has room for the others, and only reads as far as there are samples', () => {
    const [low, high] = rangeOf([{ ...line(50, 60, 900), count: 2 }], { least: 10 }, [
      70,
      null,
      95,
    ]);
    check(low).toBeLessThan(50);
    check(high).toBeGreaterThan(95);
    check(high).toBeLessThan(100);
  });
});
