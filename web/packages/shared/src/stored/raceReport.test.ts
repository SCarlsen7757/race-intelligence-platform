import { describe, expect, it } from 'vitest';
import type { CarTiming, LapTiming, PitVisit } from '../history/contracts';
import { positions } from '../race/LapCharts';
import { booked, gapLines } from './lines';
import { behindWinner, ownTiming, raceGaps, raceReport } from './raceReport';

/** Laps of these many seconds from second 100 on, each with equal sectors. */
function car(
  entryNumber: number,
  seconds: readonly number[],
  rest: Partial<CarTiming> = {},
): CarTiming {
  let at = 100;
  const laps = seconds.map((time, i): LapTiming => {
    at += time;
    const ms = time * 1000;
    return {
      lapNumber: i + 1,
      crossedAt: at,
      lapTimeMs: ms,
      sectorMs: [ms / 4, ms / 2, ms],
      position: entryNumber,
      isValid: true,
    };
  });

  return {
    entryNumber,
    recordingIds: [],
    driverId: `id ${entryNumber}`,
    isComputer: false,
    displayName: `Driver ${'ABCDEFGH'[entryNumber]}`,
    finishStatus: 1,
    position: entryNumber,
    completedLaps: seconds.length,
    laps,
    pitVisits: [],
    ...rest,
  };
}

const stop = (inLap: number, stopped = true): PitVisit => ({
  inLap,
  outLap: inLap + 1,
  seconds: 25,
  stopped,
});

const names = (cars: readonly { key: string }[]) =>
  new Map(cars.map(({ key }) => [key, key] as const));

describe('the result', () => {
  it('has those who finished first, and then how far the others got', () => {
    const cars = [
      car(1, [90], { finishStatus: 2 }),
      car(2, [90, 90, 90], { finishStatus: 2, position: 6 }),
      // Lapped, but it finished.
      car(4, [120, 120]),
      car(3, [90, 91, 90]),
      // Nothing is known of it.
      car(5, [], { finishStatus: -1 }),
    ];

    expect(raceReport(cars, true).map(({ entryNumber }) => entryNumber)).toEqual([3, 4, 2, 1, 5]);
  });

  it('is decided at the line when somebody has left and two have the same place', () => {
    const cars = [car(1, [90, 95], { position: 1 }), car(2, [90, 94], { position: 1 })];

    expect(raceReport(cars, true).map(({ entryNumber }) => entryNumber)).toEqual([2, 1]);
  });

  it('is by best lap outside a race, with those without one last', () => {
    const cars = [car(1, []), car(2, [91]), car(3, []), car(4, [95, 90])];

    expect(raceReport(cars, false).map(({ entryNumber }) => entryNumber)).toEqual([4, 2, 1, 3]);
  });

  it('says how far behind the winner everybody was', () => {
    const [winner, second, lapped, unseen] = raceReport(
      [
        car(1, [90, 90, 90]),
        car(2, [91, 90, 90.5]),
        car(3, [130, 130]),
        car(4, [130, 130, 130]).laps.length === 3
          ? { ...car(4, [130, 130, 130]), laps: [{ lapNumber: 3, sectorMs: [] }] }
          : car(4, []),
      ],
      true,
    );

    expect(behindWinner(winner!, second!)).toEqual({ seconds: 1.5 });
    expect(behindWinner(winner!, lapped!)).toEqual({ laps: 1 });
    expect(behindWinner(winner!, unseen!)).toBeNull();
  });
});

describe('a driver', () => {
  it('has the best of each sector from different valid laps', () => {
    const timing: CarTiming = {
      ...car(1, []),
      laps: [
        { lapNumber: 1, lapTimeMs: 90, sectorMs: [20, 50, 90], isValid: true },
        { lapNumber: 2, lapTimeMs: 85, sectorMs: [25, 45, 85] },
        { lapNumber: 3, lapTimeMs: 60, sectorMs: [10, 30, 60], isValid: false },
      ],
    };
    const [report] = raceReport([timing], true);

    // Not known to be invalid is not invalid.
    expect(report!.bestLapMs).toBe(85);
    expect(report!.bestSectors).toEqual([20, 20, 40]);
    expect(report!.possibleMs).toBe(80);
  });

  it('has a stint up to each stop, and its pace is without the slow laps', () => {
    const timing = car(1, [99, 90, 92, 91, 110, 120, 88, 88, 100], {
      pitVisits: [stop(5), stop(8, false)],
    });

    expect(raceReport([timing], true)[0]!.stints).toEqual([
      { from: 1, to: 5, laps: [2, 3, 4], paceMs: 91_000 },
      // It drove through the pits on lap 8, which is no new stint.
      { from: 6, to: 9, laps: [7], paceMs: 88_000 },
    ]);
  });

  it('has done the laps from before the recording, and has a stint from where it began', () => {
    const before = car(1, [90, 91, 92]);
    const late: CarTiming = { ...before, laps: before.laps.slice(1) };
    const out = car(2, [], { finishStatus: 2, completedLaps: 8 });
    const [report, retired, other] = raceReport(
      [car(3, [90], { finishStatus: 2 }), out, late],
      true,
    );

    expect(report!.stints).toEqual([{ from: 2, to: 3, laps: [2, 3], paceMs: 91_500 }]);
    expect(retired).toMatchObject({ entryNumber: 2, lapsDone: 8, stints: [] });
    expect(other!.entryNumber).toBe(3);
  });

  it('has no stint after a stop that it did not come back from', () => {
    const timing = car(1, [99, 90], { pitVisits: [stop(2)] });

    expect(raceReport([timing], true)[0]!.stints).toEqual([
      { from: 1, to: 2, laps: [], paceMs: null },
    ]);
    expect(raceReport([car(1, [])], true)[0]!.stints).toEqual([]);
  });

  it('is there with only lap times when the timing was not saved', () => {
    const [report] = raceReport(
      [
        ownTiming({ entryNumber: 0, recordingIds: ['mine'], driverId: 'me', displayName: 'Me' }, [
          { lapNumber: 1, isValid: false },
          { lapNumber: 2, lapTimeMs: 90, isValid: true },
        ]),
      ],
      false,
    );

    expect(report).toMatchObject({
      displayName: 'Me',
      recordingIds: ['mine'],
      bestLapMs: 90,
      possibleMs: null,
    });
  });
});

describe('the gaps', () => {
  it('are at the end of the laps that both were seen to do', () => {
    const driver = car(1, [90, 90, 90]);
    const other = car(2, [89, 90, 95, 90]);
    const missed = {
      ...other,
      laps: other.laps.filter(({ lapNumber }) => lapNumber !== 2),
    };

    expect(raceGaps(driver, missed)).toEqual([
      { lap: 1, value: -1 },
      { lap: 3, value: 4 },
    ]);
  });

  it('have room for the four nearest, and names only for those who end inside', () => {
    const cars = raceReport(
      [1, 2, 3, 4, 5, 6, 7].map((number) => car(number, [90 + number * 2, 90])),
      true,
    );
    const { lines, range, laps } = gapLines(cars[0]!, cars, names(cars))!;

    expect(range).toEqual([-8, 8]);
    expect(laps).toEqual([1, 2]);
    expect(lines.filter(({ near }) => near === true).map(({ name }) => name)).toEqual([
      '2',
      '3',
      '4',
      '5',
    ]);
    expect(lines.filter(({ out }) => out).map(({ name }) => name)).toEqual(['6', '7']);
    expect(lines.at(-1)).toMatchObject({ name: '1', chosen: true });
  });

  it('are not there without others', () => {
    const cars = raceReport([car(1, [90])], true);

    expect(gapLines(cars[0]!, cars, names(cars))).toBeNull();
  });
});

it('begins the places on the grid, and marks the laps in the pits', () => {
  const cars = raceReport([car(3, [90, 90, 90], { gridPosition: 7, pitVisits: [stop(1)] })], true);
  const { lines } = positions(booked(cars), '3', names(cars), [])!;

  expect(lines[0]!.points).toEqual([
    { lap: 0, value: 7 },
    { lap: 1, value: 3 },
    { lap: 2, value: 3 },
    { lap: 3, value: 3 },
  ]);
  expect(lines[0]!.stops).toEqual([1, 2]);
});
