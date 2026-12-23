import { describe, expect, it } from 'vitest';
import { largestLosses, type LossOptions } from './losses';

const OPTIONS: LossOptions = {
  count: 3,
  minimumSeconds: 0.03,
  rate: 0.5,
  longest: 0.2,
  smoothing: 11,
};
const POINTS = 1001;

/** A delta curve that loses the given seconds evenly between two grid positions. */
function delta(...parts: readonly [from: number, to: number, seconds: number][]): Float64Array {
  return Float64Array.from({ length: POINTS }, (_, i) =>
    parts.reduce(
      (sum, [from, to, seconds]) =>
        sum + seconds * Math.min(1, Math.max(0, (i - from) / (to - from))),
      0,
    ),
  );
}

describe('largestLosses', () => {
  it('finds known losses, largest first', () => {
    const losses = largestLosses(
      delta([100, 150, 0.1], [400, 460, 0.3], [800, 830, 0.15]),
      OPTIONS,
    );

    expect(losses.map((loss) => Math.round(loss.seconds * 100) / 100)).toEqual([0.3, 0.15, 0.1]);
    expect(Math.abs(losses[0]!.from - 400)).toBeLessThan(10);
    expect(Math.abs(losses[0]!.to - 460)).toBeLessThan(10);
  });

  it('returns fewer when there are fewer', () => {
    expect(largestLosses(delta([400, 460, 0.3]), OPTIONS)).toHaveLength(1);
    expect(largestLosses(delta(), OPTIONS)).toHaveLength(0);
    expect(largestLosses(delta([400, 460, 0.02]), OPTIONS)).toHaveLength(0);
  });

  it('sees a loss that was won back again', () => {
    const [loss] = largestLosses(delta([300, 350, 0.2], [600, 650, -0.2]), OPTIONS);
    expect(loss!.seconds).toBeCloseTo(0.2, 1);
    expect(loss!.to).toBeLessThan(400);
  });

  it('never overlaps, and never crosses missing data', () => {
    const curve = delta([400, 500, 0.4]);
    curve.fill(Number.NaN, 440, 460);
    const losses = largestLosses(curve, OPTIONS);

    expect(losses).toHaveLength(2);
    for (const loss of losses) {
      expect(loss.to < 440 || loss.from >= 460).toBe(true);
    }
  });

  it('finds the worst part of a lap that is slow nearly everywhere', () => {
    const losses = largestLosses(delta([100, 900, 1], [500, 560, 0.3]), OPTIONS);

    for (const loss of losses) {
      expect(loss.to - loss.from).toBeLessThanOrEqual(200);
    }
    expect(losses[0]!.from).toBeLessThanOrEqual(505);
    expect(losses[0]!.to).toBeGreaterThanOrEqual(555);
  });

  it('stops at a break', () => {
    const losses = largestLosses(delta([400, 500, 0.4]), { ...OPTIONS, breaks: [450] });

    expect(losses).toHaveLength(2);
    for (const loss of losses) {
      expect(loss.to <= 450 || loss.from >= 450).toBe(true);
    }
  });

  it('ignores noise the size of the sampling', () => {
    let seed = 1;
    const noise = (): number => {
      seed = (seed * 16807) % 2147483647;
      return seed / 2147483647 - 0.5;
    };
    const curve = delta().map(() => noise() * 0.008);
    expect(largestLosses(curve, OPTIONS)).toHaveLength(0);
  });
});
