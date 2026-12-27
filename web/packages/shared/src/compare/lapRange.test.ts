import { describe, expect, it } from 'vitest';
import type { CarTiming, StoredLap, StoredRecording } from '../history/contracts';
import { lapsOver, rangeInWords, timingOf, wantedLaps } from './lapRange';
import type { StoredSessionData } from './storedSession';

/** Twelve laps of 100 s with a stop at the end of lap 5, and no telemetry of lap 9. */
const numbers = Array.from({ length: 12 }, (_, i) => i + 1);
const laps = numbers.map((lapNumber) => ({ lapNumber, lapTimeMs: 100_000 }) as StoredLap);
const recording = (recordingId: string) => ({ recordingId }) as StoredRecording;
const data = {
  entryNumber: 3,
  parts: [{ recording: recording('a') }, { recording: recording('b') }],
  laps,
  sampledLapNumbers: [...numbers, 13].filter((lap) => lap !== 9),
  recordingOf: new Map([...numbers, 13].map((lap) => [lap, recording(lap < 8 ? 'a' : 'b')])),
} as unknown as StoredSessionData;
const car = {
  // It was another one when the page was opened.
  entryNumber: 5,
  recordingIds: ['b'],
  laps: numbers.map((lapNumber) => ({ lapNumber, lapTimeMs: 100_000, sectorMs: [] })),
  pitVisits: [{ inLap: 5, outLap: 6, stopped: true }],
} as unknown as CarTiming;
const timing = timingOf(data, [{ ...car, recordingIds: ['c'], pitVisits: [] }, car]);

describe('the laps to count', () => {
  it('are those of the stint, without the ones from the grid and through the pits', () => {
    expect(lapsOver('stint', data, timing, 2)).toEqual([2, 3, 4]);
    expect(lapsOver('stint', data, timing, 5)).toEqual([2, 3, 4]);
    expect(lapsOver('stint', data, timing, 6)).toEqual([7, 8, 10, 11, 12]);
    expect(lapsOver('all', data, timing, 6)).toEqual([2, 3, 4, 7, 8, 10, 11, 12]);
  });

  it('are those of the last stint for a lap that was not finished', () => {
    expect(lapsOver('stint', data, timing, 13)).toEqual([7, 8, 10, 11, 12]);

    // Unless they stopped just before it.
    const pitVisits = [{ inLap: 12, outLap: 13, stopped: true, seconds: 30 }];
    expect(lapsOver('stint', data, { ...car, pitVisits }, 13)).toEqual([]);
    expect(lapsOver('stint', data, { ...car, pitVisits }, 12)).toEqual([
      2, 3, 4, 5, 6, 7, 8, 10, 11,
    ]);
  });

  it('can be none', () => {
    const pitVisits = [{ inLap: 1, outLap: 2, stopped: true, seconds: 30 }];
    expect(lapsOver('stint', data, { ...car, pitVisits }, 1)).toEqual([]);
  });

  it('are also those without a time', () => {
    const untimed = car.laps.map((lap) =>
      lap.lapNumber === 3 ? { ...lap, lapTimeMs: undefined } : lap,
    ) as CarTiming['laps'];
    expect(lapsOver('stint', data, { ...car, laps: untimed }, 2)).toEqual([2, 3, 4]);
  });

  it('are not guessed without the timing, but all of them can still be counted', () => {
    expect(timingOf(data, [])).toBeNull();
    expect(timingOf(data, [{ ...car, recordingIds: ['c'] }])).toBeNull();
    expect(lapsOver('stint', data, null, 2)).toBeNull();
    expect(lapsOver('all', data, null, 2)).toEqual([2, 3, 4, 5, 6, 7, 8, 10, 11, 12]);
  });
});

describe('asking for many laps', () => {
  it('leaves samples out as often in every recording', () => {
    // 6 laps of 6,000 samples.
    expect(wantedLaps(data, [2, 3, 4, 7, 8, 10])).toEqual({
      from: [
        { recordingId: 'a', laps: [2, 3, 4, 7] },
        { recordingId: 'b', laps: [8, 10] },
      ],
      every: 2,
    });
    expect(wantedLaps(data, [2, 3, 4]).every).toBe(1);
  });
});

it('says which laps they are', () => {
  expect(rangeInWords([2, 3, 4], null)).toBe('Laps 2 to 4');
  expect(rangeInWords([5], [7, 8])).toBe('Lap 5 against laps 7 to 8');
  expect(rangeInWords([2, 3], 'same')).toBe('Laps 2 to 3, and the reference is from the same laps');
  expect(rangeInWords([2, 3], [])).toBe('Laps 2 to 3, and no laps of the reference count');
});
