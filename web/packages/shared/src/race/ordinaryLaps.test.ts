import { describe, expect, it } from 'vitest';
import { ordinaryLaps } from './ordinaryLaps';

const lap = (value: number, valid = true) => ({ value, valid });
const shown = (...laps: ReturnType<typeof lap>[]) => ordinaryLaps(laps).map(({ value }) => value);

describe('the laps that belong in a chart', () => {
  it('are near the best one that counted, and not near a shortcut', () => {
    expect(shown(lap(100), lap(104), lap(107), lap(90, false), lap(99, false))).toEqual([
      100, 104, 99,
    ]);
  });

  it('are near the best of all when none counted', () => {
    expect(shown(lap(100, false), lap(107, false))).toEqual([100]);
    expect(shown()).toEqual([]);
  });
});
