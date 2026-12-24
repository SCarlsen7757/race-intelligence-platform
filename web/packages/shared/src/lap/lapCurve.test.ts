import { describe, expect, it } from 'vitest';
import {
  elapsedAt,
  lapCurve,
  lapGrid,
  placesOn,
  readPlaces,
  valueAt,
  type LapCurve,
} from './lapCurve';

const STEP = 1 / 62;

/** Drives laps with a known time at every point, and samples them on a clock that ignores the line. */
function drive(timeAt: (fraction: number) => number, startsAt: number) {
  const duration = timeAt(1);
  const time: number[] = [];
  const fraction: number[] = [];
  const fractionAt = (elapsed: number): number => {
    let low = 0;
    let high = 1;
    for (let i = 0; i < 60; i++) {
      const middle = (low + high) / 2;
      if (timeAt(middle) < elapsed) {
        low = middle;
      } else {
        high = middle;
      }
    }
    return low;
  };

  // Three samples of the laps around it, which are at a steady speed.
  const first = Math.ceil(startsAt / STEP);
  const last = Math.ceil((startsAt + duration) / STEP) - 1;
  for (let i = first - 3; i <= last + 3; i++) {
    const elapsed = i * STEP - startsAt;
    time.push(i * STEP);
    fraction.push(
      i < first ? 1 + elapsed / duration : i > last ? elapsed / duration - 1 : fractionAt(elapsed),
    );
  }

  return { time, fraction };
}

const steady = (seconds: number) => (fraction: number) => fraction * seconds;

/** The same lap, but a set number of seconds is lost evenly between two points. */
const losing = (seconds: number, lost: number, from: number, to: number) => (fraction: number) =>
  fraction * seconds + lost * Math.min(1, Math.max(0, (fraction - from) / (to - from)));

describe('lapCurve', () => {
  it('finds the lap time between samples', () => {
    for (const startsAt of [10, 10.003, 10.011]) {
      const curve = lapCurve(drive(steady(92.34), startsAt))!;
      expect(curve.duration).toBeCloseTo(92.34, 6);
      expect(curve.sample[0]).toBe(3);
    }
  });

  it('does not invent a lap time when a crossing was not seen', () => {
    const lap = drive(steady(90), 10);
    const late = lap.time.map((time, i) => (i < 3 ? time - 5 : time));

    expect(lapCurve({ ...lap, fraction: lap.fraction.slice(0, -3) })!.duration).toBeNull();
    expect(lapCurve({ ...lap, time: late })!.duration).toBeNull();
  });

  it('is not misled by a position that is read again before it changes', () => {
    // Read 62 times a second, updated 40 times a second.
    const updated = (time: number) => Math.floor(time * 40 + 1e-9) / 40;
    const time = Array.from({ length: 6000 }, (_, i) => updated(100 + i * STEP));
    const fraction = time.map((at) => ((at - 101.01) / 90 + 1) % 1);
    const curve = lapCurve({ time, fraction })!;

    expect(curve.duration).toBeCloseTo(90, 6);
    expect(elapsedAt(curve, 0.5)).toBeCloseTo(45, 6);
  });

  it('leaves out the part of the lap before, however long', () => {
    const lap = drive(steady(90), 10);
    const earlier = [0.8, 0.85, 0.9, 0.95];
    const curve = lapCurve({
      time: [...earlier.map((_, i) => i), ...lap.time],
      fraction: [...earlier, ...lap.fraction],
    })!;

    expect(curve.sample[0]).toBe(4 + 3);
    expect(curve.duration).toBeCloseTo(90, 6);
  });

  it('leaves out samples that arrive out of order', () => {
    const lap = drive(steady(90), 10.003);
    const time = [...lap.time];
    const fraction = [...lap.fraction];
    time.splice(100, 0, time[90]!);
    fraction.splice(100, 0, fraction[90]!);
    const curve = lapCurve({ time, fraction })!;

    expect(curve.fraction).toHaveLength(lap.time.length - 6);
    expect(elapsedAt(curve, 0.5)).toBeCloseTo(45, 6);
  });

  it('returns nothing for a lap without positions', () => {
    expect(lapCurve({ time: [1, 2], fraction: [null, null] })).toBeNull();
  });
});

describe('two laps against each other', () => {
  const grid = lapGrid(1001);
  const lapDelta = (lap: LapCurve, reference: LapCurve, at: Float64Array) =>
    at.map((place) => elapsedAt(lap, place) - elapsedAt(reference, place));
  const build = (timeAt: (fraction: number) => number, startsAt: number) =>
    lapCurve(drive(timeAt, startsAt))!;

  it('is zero for the same lap sampled at other moments', () => {
    const delta = lapDelta(build(steady(92), 10), build(steady(92), 200.0071), grid);
    expect(Math.max(...delta.map(Math.abs))).toBeLessThan(1e-6);
  });

  it('is right all the way round, not only at the finish', () => {
    const timeAt = losing(92, 0.3, 0.4, 0.45);
    const delta = lapDelta(build(timeAt, 10.004), build(steady(92), 110.009), grid);

    grid.forEach((at, i) => {
      expect(Math.abs(delta[i]! - (timeAt(at) - 92 * at))).toBeLessThan(0.002);
    });
    // The laps around it are at another speed, which moves the crossing by a few microseconds.
    expect(delta[1000]).toBeCloseTo(0.3, 4);
  });

  it('leaves a gap where samples are missing, and is right after it', () => {
    const lap = drive(steady(92), 10);
    const missing = (i: number) => lap.fraction[i]! > 0.3 && lap.fraction[i]! < 0.32;
    const curve = lapCurve({
      time: lap.time.filter((_, i) => !missing(i)),
      fraction: lap.fraction.filter((_, i) => !missing(i)),
    })!;
    const delta = lapDelta(curve, build(steady(92), 200), grid);

    expect(delta[310]).toBeNaN();
    expect(delta[290]).toBeCloseTo(0, 6);
    expect(delta[330]).toBeCloseTo(0, 6);
  });
});

describe('valueAt', () => {
  it('draws a line between samples, or keeps the last one for a step', () => {
    const lap = lapCurve({ time: [0, 0.1, 0.2], fraction: [0, 0.5, 1] })!;
    expect(valueAt(lap, [3, 4, 5], 0.25)).toBeCloseTo(3.5);
    expect(valueAt(lap, [3, 4, 5], 0.25, true)).toBe(3);
    expect(valueAt(lap, [3, 4, 5], 1)).toBe(5);
  });
});

describe('a whole grid at once', () => {
  /** The same numbers in every run. */
  const random = (seed: number) => () => {
    seed = (seed * 16807) % 2147483647;
    return seed / 2147483647;
  };

  it.each(Array.from({ length: 20 }, (_, seed) => seed + 1))(
    'is read as each place by itself would be (%i)',
    (seed) => {
      const next = random(seed);
      const samples = { time: [] as number[], fraction: [] as (number | null)[] };
      const values: number[] = [];
      let time = 0;
      let at = next() * 0.2;
      while (at < 1.05) {
        // With pauses longer than is allowed, places that repeat, and places that are missing.
        time += next() < 0.05 ? 0.4 : 0.05;
        at += next() < 0.1 ? 0 : next() * 0.02;
        samples.time.push(time);
        samples.fraction.push(next() < 0.05 ? null : at > 1 ? at - 1 : at);
        values.push(next() < 0.1 ? Number.NaN : next() * 100);
      }

      const curve = lapCurve(samples)!;
      const points = Array.from(curve.sample, (sample) => values[sample]!);
      // Sizes at which places fall on samples too, and one that is finer than the samples.
      for (const grid of [lapGrid(11), lapGrid(2001), curve.fraction]) {
        const [from, to] = seed % 2 === 0 ? [-Infinity, Infinity] : [curve.fraction[0]!, 0.9];
        const places = placesOn(curve, grid, from, to);
        for (const step of [false, true]) {
          expect(readPlaces(places, curve, values, step)).toEqual(
            Float32Array.from(grid, (place) =>
              valueAt(curve, points, Math.min(Math.max(place, from), to), step),
            ),
          );
        }
      }
    },
  );
});
