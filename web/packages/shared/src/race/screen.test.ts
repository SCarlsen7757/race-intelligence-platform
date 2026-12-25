import { describe, expect, it } from 'vitest';
import type { TowerRow } from '../live/contracts';
import { labelAt, nearest, PIT_LABELS, spreadLabels, TRACK_LABELS, trackLabels } from './labels';
import { lapsToGo, raceEnd } from './lapsToGo';
import { carClasses, shortNames } from './names';
import type { RaceCar } from './RaceTracker';
import { closing, levelOn, standings } from './standings';

const row = (driverKey: string, more: Partial<TowerRow> = {}): TowerRow => ({
  driverKey,
  displayName: driverKey,
  isComputer: false,
  currentSectorMs: [],
  previousSectorMs: [],
  bestSectorMs: [],
  pitStopStatus: -1,
  finishStatus: 0,
  tier: 'Observed',
  ...more,
});

describe('labels round the circle', () => {
  const overlaps = (places: readonly number[], ring = TRACK_LABELS) => {
    const at = spreadLabels(places, ring).map((share) => labelAt(share, ring));
    return at.some(([x, y], i) =>
      at.some(
        ([u, v], j) =>
          j > i && Math.abs(x - u) < ring.width - 1 && Math.abs(y - v) < ring.height - 1,
      ),
    );
  };

  it.each([
    ['thirty cars in one long row', Array.from({ length: 30 }, (_, i) => i * 0.008)],
    ['a row over the start line', Array.from({ length: 12 }, (_, i) => 0.95 + i * 0.01)],
    ['two rows', Array.from({ length: 24 }, (_, i) => (i < 12 ? 0.2 : 0.7) + i * 0.004)],
    ['cars in the same place', [0.25, 0.25, 0.25]],
  ])('do not overlap with %s, and keep their order', (_name, places) => {
    expect(overlaps(places)).toBe(false);
    const spread = spreadLabels(places, TRACK_LABELS);
    expect([...spread].sort((a, b) => a - b)).toEqual(spread);
    expect(spread.at(-1)! - spread[0]!).toBeLessThan(1);
  });

  it.each([2, 20, 28, 32, 36, 40, 50, 60])(
    'do not overlap with %i cars, close or spread out',
    (cars) => {
      for (const apart of [0.001, 0.01, 1 / 61]) {
        const places = Array.from({ length: cars }, (_, i) => 0.3 + i * apart);
        expect(overlaps(places, trackLabels(cars)), `${apart} apart`).toBe(false);
      }
    },
  );

  it('are only small when there are too many cars', () => {
    expect(trackLabels(30)).toBe(TRACK_LABELS);
    expect(trackLabels(60)).not.toBe(TRACK_LABELS);
  });

  it('do not overlap in the pits either', () => {
    expect(overlaps([-0.03, -0.02, 0.01, 0.02, 0.02, 0.02, 0.03, 0.04], PIT_LABELS)).toBe(false);
  });

  it('stay at the car when there is room', () => {
    expect(spreadLabels([0.1, 0.5], TRACK_LABELS)).toEqual([0.1, 0.5]);
    expect(spreadLabels([0.1], TRACK_LABELS)).toEqual([0.1]);
  });
});

describe('short names', () => {
  it('are of the last name, with an initial for two who would be the same', () => {
    const names = shortNames([
      row('1', { displayName: 'Ada Ash' }),
      row('2', { displayName: 'Tom Smith' }),
      row('3', { displayName: 'Kim Smithers' }),
      row('4', { displayName: 'Åse Ø. Ørsted-Holm' }),
      row('5', { displayName: 'zed' }),
      row('6', { displayName: '' }),
    ]);

    expect([...names.values()]).toEqual(['ASH', 'TSM', 'KSM', 'ØRS', 'ZED', '']);
  });
});

describe('classes', () => {
  it('have the same order whoever leads, and none when there is only one', () => {
    const cars = [row('a', { simCarClassId: '1703' }), row('b', { simCarClassId: '253' })];

    expect([...carClasses(cars)]).toEqual([
      ['253', 0],
      ['1703', 1],
    ]);
    expect(carClasses([...cars].reverse())).toEqual(carClasses(cars));
    expect(carClasses(cars.slice(1)).size).toBe(0);
  });
});

describe('the timing table', () => {
  it('uses the gaps of the simulator until the cars have been followed', () => {
    const table = standings(
      [
        row('a'),
        row('b', { gapToCarAheadMs: 1500 }),
        row('c', { gapToCarAheadMs: 2000 }),
        row('d'),
      ],
      null,
    );

    expect(table.map(({ interval }) => interval)).toEqual([null, 1.5, 2, null]);
    expect(table.map(({ toLeader }) => toLeader)).toEqual([0, 1.5, 3.5, null]);
  });

  it('gives no gap to the leader over a car that is not in it', () => {
    const at = (position: number) =>
      row(String(position), { position, gapToCarAheadMs: position === 1 ? null : 1500 });
    const gaps = (...positions: number[]) =>
      standings(positions.map(at), null).map(({ toLeader, interval }) => [toLeader, interval]);

    expect(gaps(1, 2, 3)).toEqual([
      [0, null],
      [1.5, 1.5],
      [3, 1.5],
    ]);
    expect(gaps(1, 3, 4)).toEqual([
      [0, null],
      [null, 1.5],
      [null, 1.5],
    ]);
    expect(gaps(2, 3)).toEqual([
      [null, 1.5],
      [null, 1.5],
    ]);
  });
});

describe('closing in', () => {
  const at = Array.from({ length: 200 }, (_, i) => i);
  const log = (pace: number, behind: number) => ({
    at,
    progress: at.map((second) => 5 + (second - behind) / pace),
  });
  const race = (stintFrom: number | null, inPit = false) => ({
    at: 199,
    flagged: false,
    byTime: true,
    flags: [],
    stops: [],
    story: { laps: new Map(), happenings: [], sectors: new Map(), names: new Map() },
    logs: new Map([
      ['a', log(60, 0)],
      ['b', log(59, 10)],
    ]),
    cars: ['a', 'b'].map((key) => ({
      row: row(key),
      share: 0.3,
      laps: 8.3,
      pace: 60,
      inPit: key === 'b' && inPit,
      stintFrom: key === 'b' ? stintFrom : null,
    })),
  });

  it('is how much of the gap has gone in a lap', () => {
    expect(closing(race(null), 'a', 'b')).toBeCloseTo(1, 1);
    expect(closing(race(5), 'a', 'b')).toBeCloseTo(1, 1);
  });

  it('says on which lap they are level', () => {
    // 6.8 seconds apart after 8.3 laps, and 1.02 closer every lap: level after 14.99.
    expect(levelOn(race(null), 'a', 'b', 20)).toBe(15);
    expect(levelOn(race(null), 'a', 'b', 5)).toBeNull();
    expect(levelOn(race(null), 'a', 'b', null)).toBeNull();
    expect(levelOn(race(9), 'a', 'b', 20)).toBeNull();
  });

  it('is unknown when one of them was in the pits on that lap', () => {
    expect(closing(race(9), 'a', 'b')).toBeNull();
    expect(closing(race(null, true), 'a', 'b')).toBeNull();
  });
});

describe('the end of the race', () => {
  const car = (laps: number): RaceCar => ({
    row: row('leader'),
    share: laps % 1,
    laps,
    pace: 60,
    inPit: false,
    stintFrom: null,
  });

  it('is what the length says it is counted in', () => {
    const clock = { secondsRemaining: 60, extraLap: false };

    expect(raceEnd({ unit: 'Laps', laps: 30 }, clock)).toEqual({ laps: 30 });
    expect(raceEnd({ unit: 'Time', laps: 30, durationSeconds: 1800 }, clock)).toBe(clock);
    expect(raceEnd({ unit: 'Laps' }, clock)).toBeNull();
    expect(raceEnd(null, null)).toBeNull();
  });

  /** The clock was up when the leader was half way round lap 11. */
  it.each([
    [10.7, 12, false, 0.3],
    [10.7, 12, true, 1.3],
    [11.2, 42, true, 0.8],
  ])('does not move once the time is up: %d laps', (laps, secondsAgo, extraLap, left) => {
    const end = { secondsRemaining: -secondsAgo, extraLap };
    expect(lapsToGo([car(laps)], 'leader', end)).toBeCloseTo(left);
  });
});

it('finds the mark that was meant, and the one on top when they are in the same place', () => {
  const places = [
    [0, 0],
    [10, 0],
    [10, 0],
    [16, 0],
  ] as const;

  expect(nearest([4, 0], places)).toBe(0);
  expect(nearest([10, 3], places)).toBe(2);
  expect(nearest([14, 0], places)).toBe(3);
});
