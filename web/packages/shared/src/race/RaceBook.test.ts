import { describe, expect, it } from 'vitest';
import type { LapRecord, TowerRow } from '../live/contracts';
import { simulateRace } from '../testing/simulatedRace';
import { lapTimes, positions } from './LapCharts';
import { fastestSectors, placesOf, RaceBook } from './RaceBook';
import { RaceTracker } from './RaceTracker';

const row = (driverKey: string, more: Partial<TowerRow> = {}): TowerRow => ({
  driverKey,
  displayName: driverKey,
  isComputer: false,
  completedLaps: 0,
  position: 1,
  currentSectorMs: [],
  previousSectorMs: [],
  bestSectorMs: [],
  pitLaneState: 0,
  pitStopStatus: -1,
  finishStatus: 0,
  tier: 'Observed',
  ...more,
});

const said = (book: RaceBook) => book.story.happenings.map(({ lap, what }) => `${lap} ${what}`);
const flag = (number: number, colour: 'yellow' | 'green') => ({ number, flag: colour, part: null });

describe('the laps of the race', () => {
  it('are written down at the line, with the place there', () => {
    const book = new RaceBook();
    book.push(0, [row('a', { position: 3 })], []);
    book.push(30, [row('a', { position: 2 })], []);
    book.push(60, [row('a', { position: 2, completedLaps: 1 })], []);
    book.push(80, [row('a', { position: 5, completedLaps: 1, inPitLane: true })], []);
    book.push(120, [row('a', { position: 6, completedLaps: 2 })], []);
    const laps = book.story.laps.get('a')!;

    expect(laps.map(({ lap, position, pit }) => [lap, position, pit])).toEqual([
      [0, 3, false],
      [1, 2, false],
      [2, 6, true],
    ]);
    expect(placesOf('a', laps).map(({ lap, what }) => [lap, what])).toEqual([
      [1, 'P3 to P2'],
      [2, 'P2 to P6'],
    ]);
  });

  it('say nothing about places between laps that were not seen', () => {
    const book = new RaceBook();
    book.push(0, [row('a', { position: 3, completedLaps: 4 })], []);
    book.push(60, [row('a', { position: 3, completedLaps: 5 })], []);
    book.push(300, [row('a', { position: 9, completedLaps: 8 })], []);

    expect(placesOf('a', book.story.laps.get('a')!)).toEqual([]);
  });

  it('start again when the race does', () => {
    const book = new RaceBook();
    for (const [at, completedLaps] of [
      [0, 0],
      [60, 1],
      [120, 2],
      [130, 0],
      [150, 0],
      [200, 1],
    ] as const) {
      book.push(at, [row('a', { completedLaps })], []);
    }

    expect(book.story.laps.get('a')!.map(({ lap, at }) => [lap, at])).toEqual([
      [0, 0],
      [1, 200],
    ]);
  });

  it('stay when the timing goes on from a collector that is a moment behind', () => {
    const book = new RaceBook();
    book.push(0, [row('a', { completedLaps: 9, position: 4 })], []);
    book.push(60, [row('a', { completedLaps: 10, position: 3 })], []);
    book.push(60.5, [row('a', { completedLaps: 9, position: 4 })], []);
    book.push(61, [row('a', { completedLaps: 10, position: 3 })], []);
    book.push(120, [row('a', { completedLaps: 11, position: 2 })], []);

    expect(book.story.laps.get('a')!.map(({ lap, position }) => [lap, position])).toEqual([
      [10, 3],
      [11, 2],
    ]);
  });

  it('are a new story only when there is something new', () => {
    const book = new RaceBook();
    book.push(0, [row('a')], []);
    const { story } = book;
    book.push(1, [row('a', { position: 2 })], []);

    expect(book.story).toBe(story);
  });
});

describe('the best sectors', () => {
  it('are from any lap that counted', () => {
    const book = new RaceBook();
    const best = { bestSectorMs: [30, 62, 92] };
    book.push(0, [row('a', { ...best, previousSectorMs: [31, 61, 93] })], []);
    book.push(
      60,
      [row('a', { ...best, previousSectorMs: [20, 40, 60], previousLapValid: false })],
      [],
    );
    book.push(120, [row('b', { bestSectorMs: [29, 70, 101] })], []);

    expect(book.story.sectors.get('a')).toEqual([30, 30, 30]);
    expect(fastestSectors(book.story)).toEqual([29, 30, 30]);
  });

  it('are not there for a sector that nobody has driven', () => {
    const book = new RaceBook();
    book.push(0, [row('a', { bestSectorMs: [null, null, null] })], []);

    expect(fastestSectors(book.story)).toEqual([null, null, null]);
  });
});

describe('what happened', () => {
  it('is not what was already so', () => {
    const book = new RaceBook();
    book.push(0, [row('a', { penaltyCount: 1, finishStatus: 2 })], []);

    expect(said(book)).toEqual([]);
  });

  it('is penalties, retirements and the finish', () => {
    const book = new RaceBook();
    book.push(0, [row('a'), row('b', { completedLaps: 3 })], []);
    book.push(1, [row('a', { penaltyCount: 1 }), row('b', { completedLaps: 3 })], []);
    book.push(2, [row('a'), row('b', { completedLaps: 3, finishStatus: 2 })], []);
    book.push(3, [row('a', { completedLaps: 1, finishStatus: 1 })], []);

    expect(said(book)).toEqual(['1 Penalty', '4 Out of the race', '1 Finished P1']);
  });

  it('is a yellow once, and that it is clear only when that was seen', () => {
    const book = new RaceBook();
    const rows = [row('a', { completedLaps: 2 })];
    book.push(0, rows, [flag(1, 'yellow'), flag(2, 'yellow')]);
    book.push(1, rows, [flag(1, 'yellow'), flag(2, 'yellow')]);
    book.push(2, rows, [flag(1, 'green')]);
    book.push(3, rows, [flag(1, 'green')]);

    expect(said(book)).toEqual([
      '3 Yellow in sector 1',
      '3 Yellow in sector 2',
      '3 Sector 1 is clear',
    ]);
  });

  it('still has the name of a driver who has left', () => {
    const book = new RaceBook();
    book.push(0, [row('a')], []);
    book.push(1, [], []);

    expect(book.story.names.get('a')).toBe('a');
  });

  it('is not a visit to the pits that was not seen to its end', () => {
    const tracker = new RaceTracker();
    const cars = [{ key: 'a', classId: 'x', pace: 60, grid: 1, stops: [{ lap: 2, seconds: 10 }] }];
    const race = [...simulateRace({ cars, until: 300 })]
      // It comes in just before the line at 121 s.
      .filter(({ seconds }) => seconds < 120 || seconds > 160)
      .map(({ snapshot }) => tracker.push(snapshot))
      .at(-1)!;

    expect(race.story.happenings).toEqual([]);
  });

  it('is a stop or a drive through the pits, with the time in the lane', () => {
    const tracker = new RaceTracker();
    const cars = [
      { key: 'a', classId: 'x', pace: 60, grid: 1, stops: [{ lap: 2, seconds: 10 }] },
      { key: 'b', classId: 'x', pace: 60, grid: 2, stops: [{ lap: 3, seconds: 0 }] },
    ];
    const race = [...simulateRace({ cars, until: 300 })]
      .map(({ snapshot }) => tracker.push(snapshot))
      .at(-1)!;

    expect(race.story.happenings.map(({ driverKey, lap, what }) => [driverKey, lap, what])).toEqual(
      [
        ['a', 2, 'Stop, 31 s in the pit lane'],
        ['b', 3, 'Drove through the pits, 21 s in the pit lane'],
      ],
    );
  });
});

describe('the charts of the laps', () => {
  const names = new Map([
    ['a', 'AAA'],
    ['b', 'BBB'],
  ]);
  const booked = (...places: number[]) =>
    places.map((position, lap) => ({ lap, at: lap * 60, position, pit: lap === 2 }));
  const story = {
    laps: new Map([
      ['a', booked(1, 2, 2)],
      ['b', booked(2, 1, 1)],
    ]),
    happenings: [],
    sectors: new Map(),
    names: new Map(),
  };

  it('have everybody from the start', () => {
    const { lines, laps, range } = positions(story.laps, 'b', names, ['a'])!;

    expect(laps).toEqual([0, 2]);
    expect(range).toEqual([1, 2]);
    expect(lines.map(({ name, chosen, out, stops }) => [name, chosen, out, stops])).toEqual([
      ['AAA', false, true, [2]],
      ['BBB', true, false, [2]],
    ]);
  });

  it('are not there before the first lap', () => {
    const start = { ...story, laps: new Map([['a', booked(1)]]) };

    expect(positions(start.laps, 'a', names, [])).toBeNull();
    expect(lapTimes(['a'], {}, names)).toBeNull();
  });

  it('leave out laps that are not near the best one of the same car', () => {
    const lap = (lapNumber: number, lapTimeMs: number | null, valid = true) => ({
      lapNumber,
      lapTimeMs,
      sectorMs: [],
      valid,
    });
    const history = (driverKey: string, ...laps: LapRecord[]) => ({
      type: 'lapHistory' as const,
      roomId: 'room',
      driverKey,
      truncated: false,
      laps,
    });
    const { range, laps, lines } = lapTimes(
      ['a', 'b'],
      {
        a: history('a', lap(1, 61_500), lap(2, 60_000), lap(3, 95_000), lap(4, null)),
        // The shortcut did not count, so it does not decide which laps are slow.
        b: history('b', lap(1, 70_000), lap(2, 71_000), lap(3, 50_000, false)),
      },
      names,
    )!;

    expect(range).toEqual([71_000, 60_000]);
    expect(laps).toEqual([1, 4]);
    expect(lines.map(({ points }) => points.map(({ lap: number }) => number))).toEqual([
      [1, 2],
      [1, 2],
    ]);
  });
});
