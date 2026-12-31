import { describe, expect, it } from 'vitest';
import type { LapEntry } from './comparison';
import { cornerParts, cornerTimes } from './cornerTimes';
import type { LapTrace } from './simLaps';
import { createTrack } from './track';

const track = createTrack(2000);
const at = (share: number) => Math.round(share * track.end);
/** Three parts: from the line, and two corners. */
const sim = { corners: () => [at(0.2), at(0.6)] };

/** A lap that takes so long in each of the three parts. */
function lap(...seconds: readonly [number, number, number]): LapTrace {
  const places = [0, at(0.2), at(0.6), track.end];
  const elapsed = new Float64Array(track.end + 1);
  let before = 0;
  seconds.forEach((time, part) => {
    const [from, to] = [places[part]!, places[part + 1]!];
    for (let i = from; i <= to; i++) {
      elapsed[i] = before + (time * (i - from)) / (to - from);
    }
    before += time;
  });

  return { elapsed, sampleCount: 1, values: {}, calculated: [], started: true, complete: true };
}

function table(laps: readonly LapTrace[], invalid: readonly number[] = []) {
  const entries = laps.map(({ elapsed }, i): LapEntry => ({
    number: i + 1,
    timeMs: elapsed[track.end]! * 1000,
    valid: !invalid.includes(i + 1),
    recorded: true,
  }));

  return cornerTimes(
    cornerParts(sim, track, laps[0]!),
    track,
    entries,
    new Map(laps.map((trace, i) => [i + 1, trace])),
  );
}

describe('the time in each corner', () => {
  it('has the best of every lap, and rows that add up to the lap', () => {
    const { rows } = table([lap(10, 20, 30), lap(11, 19, 30.5)]);

    expect(rows.map(({ corner }) => corner)).toEqual([0, 1, 2, null]);
    expect(rows.map(({ best }) => best!.lap)).toEqual([1, 2, 1, 1]);
    expect(rows[1]!.losses[0]).toBeCloseTo(1);
    const [line, first, second, whole] = rows.map(({ best, losses }) => best!.seconds + losses[1]!);
    expect(line! + first! + second!).toBeCloseTo(whole!);
    expect(whole).toBeCloseTo(60.5);
  });

  it('tells a corner where time is always lost from one bad lap', () => {
    const { rows } = table([
      lap(10, 20, 30),
      lap(10, 20.4, 30),
      lap(10, 20.4, 30),
      lap(10, 20.4, 30),
      lap(10, 20.4, 38),
    ]);

    expect(rows[1]!.usual).toBeCloseTo(0.4);
    expect(rows[1]!.spread).toBeCloseTo(0);
    expect(rows[2]!.usual).toBeCloseTo(0);
    expect(rows[2]!.spread).toBeCloseTo(0);
    expect(rows[2]!.losses[4]).toBeCloseTo(8);
  });

  it('shows a lap that is not valid, but does not measure by it', () => {
    const { laps, rows } = table(
      [lap(10, 20, 30), lap(10, 18, 30), lap(10, 21, 30), lap(10, 22, 30)],
      [2],
    );

    expect(laps).toHaveLength(4);
    expect(rows[1]!.best).toEqual({ lap: 1, seconds: expect.closeTo(20) as number });
    expect(rows[1]!.losses[1]).toBeCloseTo(-2);
    expect(rows[1]!.usual).toBeCloseTo(1);
  });

  it('leaves out only the corners that a lap has no time in', () => {
    const unfinished = lap(10, 19, 30);
    unfinished.elapsed.fill(Number.NaN, at(0.7));
    const { rows } = table([lap(10, 20, 30), lap(10, 20, 30), unfinished]);

    expect(rows.map(({ losses }) => Number.isNaN(losses[2]))).toEqual([false, false, true, true]);
    expect(rows[1]!.best!.lap).toBe(3);
    // Two laps are too few to say what is usual.
    expect(rows.map(({ usual }) => usual === null)).toEqual([false, false, true, true]);
  });

  it('has a column for a lap that could not be read', () => {
    const entries = [1, 2, 3].map((number) => ({
      number,
      timeMs: 60_000,
      valid: true,
      recorded: number !== 2,
    }));
    const { laps, rows } = cornerTimes(
      cornerParts(sim, track, lap(10, 20, 30)),
      track,
      entries,
      new Map([
        [1, lap(10, 20, 30)],
        [3, lap(10, 21, 30)],
      ]),
    );

    expect(laps).toHaveLength(3);
    expect(rows[1]!.losses).toEqual([expect.closeTo(0), Number.NaN, expect.closeTo(1)]);
    expect(rows[1]!.second).toBe(3);
  });

  it('has only the whole lap when nobody braked', () => {
    const entries = [{ number: 1, timeMs: 60_000, valid: true, recorded: true }];
    const only = lap(10, 20, 30);
    const { rows } = cornerTimes(
      cornerParts({ corners: () => [] }, track, only),
      track,
      entries,
      new Map([[1, only]]),
    );

    expect(rows.map(({ corner }) => corner)).toEqual([null]);
  });

  it('has no row for the line when a corner starts there', () => {
    const entries = [{ number: 1, timeMs: 60_000, valid: true, recorded: true }];
    const only = lap(10, 20, 30);
    const { rows } = cornerTimes(
      cornerParts({ corners: () => [0, at(0.5)] }, track, only),
      track,
      entries,
      new Map([[1, only]]),
    );

    expect(rows.map(({ corner }) => corner)).toEqual([1, 2, null]);
  });
});
