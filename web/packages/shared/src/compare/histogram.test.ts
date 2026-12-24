import { describe, expect, it } from 'vitest';
import { binsFor, inOrder, insideOf, middleOf, sharesBetween, sharesOf } from './histogram';

const evenly = (from: number, to: number, count = 1000) =>
  inOrder(Array.from({ length: count }, (_, i) => from + ((to - from) * i) / (count - 1)));

describe('the bins', () => {
  it('have round numbers between them, for both laps together', () => {
    const bins = binsFor({}, [evenly(61.3, 80), evenly(70, 98.8)])!;

    expect(bins.width).toBe(1);
    expect(bins.from).toBe(61);
    expect(bins.from + bins.count * bins.width).toBe(99);
  });

  it('have one that ends at zero when it is in the middle', () => {
    const { from, width, count } = binsFor({ range: 'centred' }, [evenly(-180, 95)])!;

    expect(from).toBe(-(from + width * count));
    expect(Number.isInteger(from / width)).toBe(true);
  });

  it('are around whole numbers for a gear', () => {
    expect(binsFor({ step: true }, [inOrder([2, 3, 3, 6])])).toEqual({
      from: 1.5,
      width: 1,
      count: 5,
    });
  });

  it('do not give a few rare values most of the room', () => {
    const { from, width, count } = binsFor({}, [inOrder([...evenly(0, 100, 2000), 5000])])!;

    expect(from + width * count).toBeLessThanOrEqual(110);
  });

  it('are there for a value that never changes, and not for nothing', () => {
    const bins = binsFor({ decimals: 1 }, [inOrder([3, 3, 3])])!;
    expect(sharesOf(inOrder([3, 3, 3]), bins).reduce((sum, share) => sum + share)).toBeCloseTo(100);
    expect(binsFor({}, [inOrder([Number.NaN])])).toBeNull();
  });
});

describe('the samples of a part', () => {
  const inside = (fraction: (number | null)[], part: readonly [number, number] | null) =>
    fraction.map((_, at) => at).filter(insideOf({ fraction }, part));

  it('are not those of the lap before or after, when the lap counter was late or early', () => {
    const fraction = [0.98, 0.99, 0, 0.01, 0.5, 0.98, 0.99, 0, 0.01];

    expect(inside(fraction, null)).toEqual([2, 3, 4, 5, 6]);
    expect(inside(fraction, [0, 0.2])).toEqual([2, 3]);
    expect(inside(fraction, [0.9, 1])).toEqual([5, 6]);
  });

  it('are all of them for the whole lap when there are no positions, and none for a part', () => {
    expect(inside([null, null], null)).toEqual([0, 1]);
    expect(inside([null, null], [0, 1])).toEqual([]);
  });
});

describe('the shares', () => {
  it('are percentages of everything that is known, with both ends of the scale', () => {
    const values = inOrder([0, 0, 50, 100, Number.NaN]);
    const shares = sharesOf(values, binsFor({ range: [0, 100] }, [values])!);

    expect(shares[0]).toBe(50);
    expect(shares.at(-1)).toBe(25);
    expect(shares.reduce((sum, share) => sum + share)).toBeCloseTo(100);
  });

  it.each([30.5 * 3.6, 0.1 + 0.2, -30.5 * 3.6, 7 * 0.1])(
    'have a value that is always %d, also when it is on the edge of a bin',
    (value) => {
      const values = inOrder([value, value]);
      const shares = sharesOf(values, binsFor({ decimals: 1 }, [values])!);

      expect(shares.reduce((sum, share) => sum + share)).toBeCloseTo(100);
    },
  );

  it('count what is outside the scale as time that was driven', () => {
    expect(sharesOf(inOrder([1, 1, 1, 9]), { from: 0, width: 1, count: 2 })).toEqual(
      Float64Array.of(0, 75),
    );
  });

  it('are divided by the limits', () => {
    expect(sharesBetween(inOrder([-60, -20, -10, 0, 10, 20, 30, 80]), [-50, 0, 50])).toEqual([
      12.5, 25, 50, 12.5,
    ]);
    expect(sharesBetween(inOrder([1]), [-50, 0, 50])).toEqual([0, 0, 100, 0]);
  });
});

it('the middle value is between two when there is no one in the middle', () => {
  expect(middleOf(inOrder([4, 1, 3]))).toBe(3);
  expect(middleOf(inOrder([4, 1, 3, 2]))).toBe(2.5);
});
