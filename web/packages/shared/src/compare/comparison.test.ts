import { describe, expect, it } from 'vitest';
import {
  defaultLap,
  defaultReference,
  disagreement,
  lapEntries,
  parseCompareSearch,
  readPart,
  writePart,
} from './comparison';
import { createTrack } from './track';

const lap = (lapNumber: number, lapTimeMs?: number, isValid = true) => ({
  lapNumber,
  isValid,
  ...(lapTimeMs === undefined ? {} : { lapTimeMs }),
});

describe('which laps to open on', () => {
  it('compares the latest valid lap with the fastest', () => {
    const laps = lapEntries(
      [lap(1, 95e3), lap(2, 91e3), lap(3, 92e3), lap(4, 90e3, false)],
      [1, 2, 3, 4],
    );

    expect(defaultLap(laps)?.number).toBe(3);
    expect(defaultReference(laps, defaultLap(laps))?.number).toBe(2);
  });

  it('compares with the second fastest when the latest lap is the fastest', () => {
    const laps = lapEntries([lap(1, 95e3), lap(2, 92e3), lap(3, 91e3)], [1, 2, 3]);

    expect(defaultLap(laps)?.number).toBe(3);
    expect(defaultReference(laps, defaultLap(laps))?.number).toBe(2);
  });

  it('never chooses a lap without telemetry', () => {
    const laps = lapEntries([lap(1, 92e3), lap(2, 91e3), lap(3, 93e3), lap(4, 94e3)], [1, 3]);

    expect(defaultLap(laps)?.number).toBe(3);
    expect(defaultReference(laps, defaultLap(laps))?.number).toBe(1);
  });

  it('has no reference when only one lap is valid', () => {
    const laps = lapEntries([lap(1, 92e3), lap(2, 91e3, false)], [1, 2]);

    expect(defaultLap(laps)?.number).toBe(1);
    expect(defaultReference(laps, defaultLap(laps))).toBeNull();
  });

  it('still opens on something when no lap is valid, or even finished', () => {
    expect(defaultLap(lapEntries([lap(1, 92e3, false)], [1, 2]))?.number).toBe(1);
    expect(defaultLap(lapEntries([], [5, 6]))?.number).toBe(6);
    expect(defaultLap([])).toBeNull();
  });

  it('knows a lap that has samples but was never finished', () => {
    expect(lapEntries([lap(1, 92e3)], [1, 2])).toEqual([
      { number: 1, timeMs: 92e3, valid: true, recorded: true },
      { number: 2, timeMs: null, valid: false, recorded: true },
    ]);
  });
});

describe('the address', () => {
  const track = createTrack(5793);

  it.each([
    [0, 1],
    [260, 386],
    [1200, track.end],
  ] as const)('gives back the same part: %i to %i', (from, to) => {
    expect(readPart(track, writePart(track, [from, to]))).toEqual([from, to]);
  });

  it.each([undefined, '', '0.5', '0.5-0.4', '0.2-1.5', 'a-b', '0.50000-0.50001'])(
    'has no part when it says %o',
    (text) => {
      expect(readPart(track, text)).toBeNull();
    },
  );

  it('leaves out what makes no sense', () => {
    expect(parseCompareSearch({ lap: 'x', ref: 2.5, refSession: 7, part: null })).toEqual({});
    expect(parseCompareSearch({ lap: 3, ref: 1, part: '0.1-0.2', other: 1 })).toEqual({
      lap: 3,
      ref: 1,
      part: '0.1-0.2',
    });
  });
});

describe('the check against the official lap times', () => {
  it('stays quiet while they agree', () => {
    expect(disagreement(0.541, Float64Array.of(0, 0.545))).toBeNull();
  });

  it('gives the other difference when they do not', () => {
    expect(disagreement(0.541, Float64Array.of(0, 0.45))).toBe(0.45);
  });

  it('has nothing to say without a time or without the finish', () => {
    expect(disagreement(null, Float64Array.of(0, 0.45))).toBeNull();
    expect(disagreement(0.541, Float64Array.of(0, Number.NaN))).toBeNull();
  });
});
