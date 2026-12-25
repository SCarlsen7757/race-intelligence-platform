import { describe, expect, it } from 'vitest';
import type { StoredRecording, StoredSession } from './contracts';
import { driversOf, isSameDriver, withOwnNames } from './drivers';

const recording = (recordingId: string, more: Partial<StoredRecording>) =>
  ({
    recordingId,
    entryNumber: 0,
    driverMismatch: false,
    lapCount: 0,
    sampleCount: 0,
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
          sampleCount: 5,
        }),
        recording('b', { entryNumber: 0, driverName: 'Anna', lapCount: 20 }),
        recording('c', {
          entryNumber: 3,
          driverName: 'Bo',
          lapCount: 12,
          bestLapMs: 90,
          sampleCount: 7,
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
        sampleCount: 12,
        recordings: ['a', 'c'],
      },
      {
        entryNumber: 0,
        name: 'Anna',
        lapCount: 20,
        bestLapMs: null,
        sampleCount: 0,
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

  it.each([
    ['one id', { driverId: '1', name: 'Bo' }, { driverId: '1', name: 'Bob' }, true],
    ['one name and two ids', { driverId: '1', name: 'Bo' }, { driverId: '2', name: 'Bo' }, false],
    [
      'one name and one id',
      { driverId: '1', name: 'Bo' },
      { driverId: undefined, name: 'Bo' },
      true,
    ],
    ['two names', { driverId: undefined, name: 'Bo' }, { driverId: undefined, name: 'Al' }, false],
  ])('are the same person in two sessions or not, with %s', (_, one, other, same) => {
    expect(isSameDriver(one, other)).toBe(same);
  });
});
