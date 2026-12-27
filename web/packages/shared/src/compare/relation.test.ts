import { describe, expect, it } from 'vitest';
import {
  including,
  lineOf,
  middleLine,
  pointsOf,
  rangeOf,
  reachLine,
  type Points,
  isAlone,
} from './relation';

const always = () => true;
const points = (pairs: readonly (readonly [number, number])[]): Pick<Points, 'x' | 'y'> => ({
  x: Float64Array.from(pairs, ([x]) => x),
  y: Float64Array.from(pairs, ([, y]) => y),
});

describe('the points', () => {
  const reading = {
    time: [0, 1, 2, 3],
    fraction: [0.1, 0.3, 0.5, 0.7],
    lines: { across: [1, 2, 3, 4], up: [10, Number.NaN, 30, 40] },
    steps: { gear: [1, 1, 2, 2] },
  };

  it('are the samples in the part where both values are known', () => {
    expect(pointsOf(reading, { x: 'across', y: 'up' }, always)).toMatchObject(
      points([
        [1, 10],
        [3, 30],
        [4, 40],
      ]),
    );
    expect(pointsOf(reading, { x: 'gear', y: 'up' }, (at) => at > 0 && at < 3)).toMatchObject(
      points([[2, 30]]),
    );
  });

  it('can be only those while another value is high enough', () => {
    const when = { series: 'gear', above: 1 };
    expect(pointsOf(reading, { x: 'across', y: 'up' }, always, when)).toMatchObject(
      points([
        [3, 30],
        [4, 40],
      ]),
    );
    expect(
      pointsOf(reading, { x: 'across', y: 'up' }, always, { series: 'other', above: 1 }).x,
    ).toHaveLength(0);
  });

  it('are none when one of the values was not recorded', () => {
    expect(pointsOf(reading, { x: 'across', y: 'other' }, always).x).toHaveLength(0);
  });
});

describe('the scale', () => {
  it('is for everything together, with a little room', () => {
    const [low, high] = rangeOf({}, [Float64Array.of(0, 50), Float64Array.of(20, 100)])!;
    expect(low).toBeCloseTo(-3);
    expect(high).toBeCloseTo(103);
  });

  it('can have zero in the middle, or fixed ends', () => {
    const [low, high] = rangeOf({ range: 'centred' }, [Float64Array.of(-2, 1)])!;
    expect(low).toBe(-high);
    expect(rangeOf({ range: [0, 100] }, [Float64Array.of(5)])).toEqual([0, 100]);
  });

  it('is there for one value, and not for nothing', () => {
    expect(rangeOf({}, [Float64Array.of(5, 5)])).toEqual([4, 6]);
    expect(rangeOf({ range: 'centred' }, [Float64Array.of(0)])).toEqual([-1, 1]);
    expect(rangeOf({}, [new Float64Array()])).toBeNull();
  });
});

it('a scale can be made longer for a line, and keeps its middle', () => {
  expect(including([-1, 1], [0.5, Number.NaN, 1.25])).toEqual([-1.25, 1.25]);
  expect(including([-1, 1], [0.5])).toEqual([-1, 1]);
});

it('a chart without a line has none for as many values as another one draws a line through', () => {
  const many = Array.from({ length: 300 }, (_, i): [number, number] => [i / 3, i % 7]);
  const known = (kind: 'middle' | 'none') =>
    lineOf(kind, { at: [], ...points(many) }, [0, 100]).filter(([x]) => !Number.isNaN(x));

  expect(known('middle')).toHaveLength(30);
  expect(known('none')).toEqual([]);
});

describe('the line of the middle', () => {
  it('follows the values, and is not moved by a few that are far off', () => {
    const pairs = Array.from({ length: 3000 }, (_, i): [number, number] => [
      i / 30,
      i % 10 === 0 ? 5000 : (i / 30) * 2,
    ]);
    for (const [x, y] of middleLine(points(pairs), [0, 100])) {
      expect(Math.abs(y - 2 * x)).toBeLessThan(0.5);
    }
  });

  it('is broken where there is too little to go by', () => {
    const line = middleLine(points(Array.from({ length: 20 }, () => [5, 1])), [0, 30]);
    expect(line.filter(([x]) => !Number.isNaN(x))).toEqual([[5, 1]]);
  });
});

describe('the line of the reach', () => {
  it('goes all the way round, as far as was reached in each direction', () => {
    const pairs = Array.from({ length: 7200 }, (_, i): [number, number] => {
      const angle = (i / 7200) * 2 * Math.PI;
      const distance = 1.5 * ((i % 20) / 19);
      return [distance * Math.cos(angle), distance * Math.sin(angle)];
    });
    const line = reachLine(points(pairs));

    expect(line[0]).toEqual(line.at(-1));
    for (const [x, y] of line) {
      expect(Math.hypot(x, y)).toBeCloseTo(1.5);
    }
  });

  it('is not pulled in by driving a long time without using the grip, or by standing still', () => {
    const still = Array.from({ length: 500 }, () => [0, 0] as const);
    const calm = Array.from({ length: 5000 }, () => [0.1, 0] as const);
    const hard = Array.from({ length: 3 }, () => [1, 0] as const);
    const bump = Array.from({ length: 2 }, () => [5, 0] as const);

    expect(reachLine(points([...still, ...calm, ...hard]))[0]).toEqual([1, 0]);
    expect(reachLine(points([...calm, ...bump]))[0]).toEqual([0.1, 0]);
    expect(reachLine(points(still))[0]![0]).toBeNaN();
  });

  it('is broken in a direction that was never tried', () => {
    const line = reachLine(points(Array.from({ length: 50 }, () => [2, 0])));
    expect(line[0]).toEqual([2, 0]);
    expect(line[9]![0]).toBeNaN();
  });

  it('goes on from its last place to its first', () => {
    const [none, some] = [[Number.NaN, Number.NaN] as const, [1, 0] as const];
    const next = [1, 1] as const;

    expect(isAlone([some, none, next, some], 0)).toBe(false);
    expect(isAlone([some, next, none, some], 3)).toBe(false);
    expect(isAlone([some, none, none, some], 0)).toBe(true);
    // A line that does not come back to where it began.
    expect(isAlone([some, none, next], 0)).toBe(true);
  });
});
