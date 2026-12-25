import { describe, expect, it } from 'vitest';
import type { StoredRecording, StoredSession } from './contracts';
import { driversOf, withOwnNames } from './drivers';

const recording = (recordingId: string, more: Partial<StoredRecording>) =>
  ({
    recordingId,
    entryNumber: 0,
    driverMismatch: false,
    lapCount: 0,
    hasTelemetry: false,
    ...more,
  }) as StoredRecording;

describe('the drivers of a session', () => {
  it('are one for each car, with everything that was recorded of it', () => {
    const session = {
      recordings: [
        recording('a', {
          entryNumber: 3,
          driverName: 'Bo',
          lapCount: 8,
          bestLapMs: 91,
        }),
        recording('b', { entryNumber: 0, driverName: 'Anna', lapCount: 20 }),
        recording('c', {
          entryNumber: 3,
          driverName: 'Bo',
          lapCount: 12,
          bestLapMs: 90,
          hasTelemetry: true,
        }),
      ],
    } as object as StoredSession;

    expect(
      driversOf(session).map(({ recordings, ...driver }) => ({
        ...driver,
        recordings: recordings.map(({ recordingId }) => recordingId),
      })),
    ).toMatchObject([
      {
        entryNumber: 3,
        name: 'Bo',
        lapCount: 20,
        bestLapMs: 90,
        hasTelemetry: true,
        recordings: ['a', 'c'],
      },
      {
        entryNumber: 0,
        name: 'Anna',
        lapCount: 20,
        bestLapMs: null,
        hasTelemetry: false,
        recordings: ['b'],
      },
    ]);
  });

  it('can be told apart when they have the same name', () => {
    const named = (entryNumber: number, displayName: string) => ({ entryNumber, displayName });

    const recordings = [
      recording('a', { entryNumber: 9, driverName: 'Bo' }),
      recording('b', { entryNumber: 1, driverName: 'Bo' }),
    ];
    expect(
      driversOf({ recordings } as object as StoredSession).map((one) => one.displayName),
    ).toEqual(['Bo (2)', 'Bo']);
    expect(withOwnNames([named(9, 'Bo'), named(1, 'Bo'), named(4, 'Anna')])).toEqual([
      named(1, 'Bo'),
      named(4, 'Anna'),
      named(9, 'Bo (2)'),
    ]);
  });
});
