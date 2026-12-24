import { describe, expect, it } from 'vitest';
import {
  beside,
  closestTo,
  numbersOf,
  onLap,
  partBetween,
  placedIn,
  shapeOf,
  sharpestIn,
  strokesOfRows,
  strokesOfTime,
  turnAt,
} from './circuit';
import type { LapTrace, Outline, TraceRow } from './simLaps';

/** Up, then right, down and back: every corner to the right, 10 m to a side. */
const square: Outline = (() => {
  const sides = [
    [0, 1],
    [1, 0],
    [0, -1],
    [-1, 0],
  ] as const;
  const [x, y] = [[0], [0]];
  for (const [right, up] of sides) {
    for (let step = 0; step < 10; step++) {
      x.push(x.at(-1)! + right);
      y.push(y.at(-1)! + up);
    }
  }
  return { x: Float32Array.from(x), y: Float32Array.from(y) };
})();

describe('a circuit', () => {
  it('is in the middle, as large as it can be, in its own shape and with north up', () => {
    const placed = placedIn(square, 220, 120, 10)!;

    expect([placed.x[0], placed.y[0]]).toEqual([60, 110]);
    expect([placed.x[20], placed.y[20]]).toEqual([160, 10]);
  });

  it('says how much space it needs', () => {
    expect(shapeOf(square)).toBeCloseTo(1);
    expect(shapeOf({ ...square, y: square.y.map((up) => up / 2) })).toBeCloseTo(11 / 6);
  });

  it('has nowhere to be without positions or without space', () => {
    const nowhere = new Float32Array(3).fill(Number.NaN);
    expect(placedIn({ x: nowhere, y: nowhere }, 200, 200, 10)).toBeNull();
    expect(placedIn(square, 200, 20, 10)).toBeNull();
  });

  it('turns the most where its corners are, also over the line', () => {
    expect(turnAt(square, 10, 2)).toBeCloseTo(-Math.PI / 2);
    expect(turnAt(square, 0, 2)).toBeCloseTo(-Math.PI / 2);
    expect(turnAt(square, 5, 2)).toBeCloseTo(0);
    expect(sharpestIn(square, [12, 28], 2)).toBe(20);
  });

  it('has its numbers on the outside of a corner', () => {
    const [x, y] = beside(square, 10, 2, 3)!;
    expect(x).toBeLessThan(0);
    expect(y).toBeGreaterThan(10);
  });

  it('has no numbers where nothing was recorded', () => {
    const cut = { x: square.x.map((x, at) => (at < 3 ? Number.NaN : x)), y: square.y };
    expect(beside(cut, 0, 2, 3)).toBeNull();
    expect(beside(cut, 10, 2, 3)).not.toBeNull();
  });

  it('is found by the closest place, but only in the part that is asked about', () => {
    expect(closestTo(square, [4, 9], [0, 40])).toEqual({ at: 14, distance: 1 });
    expect(closestTo(square, [4, 9], [25, 39])!.at).toBeGreaterThanOrEqual(25);
    expect(closestTo(square, [Number.NaN, 9], [0, 40])).toBeNull();
  });

  it('is not known where one of its two values is missing', () => {
    const cut = {
      x: square.x.map((across, at) => (at === 5 ? 1000 : across)),
      y: square.y.map((up, at) => (at === 5 ? Number.NaN : up)),
    };
    const placed = placedIn(cut, 220, 120, 10)!;
    expect(placed.x[5]).toBeNaN();
    expect([placed.x[20], placed.y[20]]).toEqual([160, 10]);
    expect(shapeOf(cut)).toBeCloseTo(1);
  });

  it('ends on the line, also when its start was not recorded', () => {
    const late = { x: square.x.map((x, at) => (at < 3 ? Number.NaN : x)), y: square.y };
    expect(closestTo(late, [0, 0], [0, 40])).toEqual({ at: 40, distance: 0 });
  });

  it('goes on over the line, but what is marked does not', () => {
    expect(closestTo(square, [4, 0], [-8, 8])).toEqual({ at: -4, distance: 0 });
    expect(closestTo(square, [0, 3], [36, 46])).toEqual({ at: 43, distance: 0 });
    expect([onLap(-4, 40), onLap(43, 40), onLap(40, 40)]).toEqual([36, 3, 40]);

    expect(partBetween(12, 5, 40)).toEqual([5, 12]);
    expect(partBetween(0, -4, 40)).toEqual([36, 40]);
    expect(partBetween(1, -4, 40)).toEqual([36, 40]);
    expect(partBetween(9, -4, 40)).toEqual([0, 9]);
    expect(partBetween(40, 43, 40)).toEqual([0, 3]);
    expect(partBetween(38, 43, 40)).toEqual([0, 3]);
    expect(partBetween(7, 7, 40)).toBeNull();
  });
});

describe('the colours', () => {
  const row = (key: string, more: Partial<TraceRow> = {}): TraceRow => ({
    key,
    name: key,
    unit: '',
    height: 1,
    colour: `--${key}`,
    about: '',
    ...more,
  });
  const rows = [
    row('speed'),
    row('brake', { fill: true, range: [0, 100] }),
    row('throttle', { fill: true, range: [0, 100] }),
  ];
  const lap = (values: Record<string, number[]>) =>
    ({
      values: Object.fromEntries(
        Object.entries(values).map(([key, series]) => [key, Float32Array.from(series)]),
      ),
    }) as unknown as LapTrace;

  it('of time are wider where it was lost, and there is nothing where it was the same', () => {
    expect(strokesOfTime([0, 0.5, -1], 6)).toEqual([
      { part: [2, 4], colour: '--lost', strength: 0.5, width: 9 },
      { part: [4, 6], colour: '--won', strength: 1, width: 5 },
    ]);
  });

  it('of a value go from its lowest to its highest', () => {
    const colour = { id: 'speed', name: 'Speed', rows: ['speed'] };
    const strokes = strokesOfRows({ rows }, colour, lap({ speed: [50, 50, 150, Number.NaN, 150] }));

    expect(strokes.map(({ part, strength }) => [part, strength])).toEqual([
      [[0, 2], 0.2],
      [[2, 3], 1],
    ]);
  });

  it('are not there where nothing was recorded, also when the rest is all the same', () => {
    const colour = { id: 'speed', name: 'Speed', rows: ['speed'] };
    const parts = (speed: number[]) =>
      strokesOfRows({ rows }, colour, lap({ speed })).map(({ part }) => part);

    expect(parts([Number.NaN, 4, 4, Number.NaN])).toEqual([[1, 3]]);
    expect(parts([Number.NaN, Number.NaN, Number.NaN])).toEqual([]);
  });

  it('of two pedals are only where they are pressed, the first one wider', () => {
    const colour = { id: 'pedals', name: 'Pedals', rows: ['brake', 'throttle'] };
    const strokes = strokesOfRows(
      { rows },
      colour,
      lap({ brake: [0, 100, 0, 0], throttle: [0, 50, 50, 50] }),
    );

    expect(strokes).toEqual([
      { part: [1, 2], colour: '--brake', strength: 1, width: 9 },
      { part: [1, 3], colour: '--throttle', strength: 0.5, width: 5 },
    ]);
  });

  it('of a value that jumps have it written once for every stretch', () => {
    expect(numbersOf([3, 3, 3, Number.NaN, 4, 4])).toEqual([
      { at: 1, text: '3' },
      { at: 4, text: '4' },
    ]);
  });
});
