import { describe, expect, it } from 'vitest';
import {
  LANE_SECONDS,
  placeOf,
  simulateRace,
  START,
  type SimulatedCar,
  type SimulatedRace,
} from '../testing/simulatedRace';
import { gapAt, gapHistory } from './gaps';
import { lapsToGo } from './lapsToGo';
import { RaceTracker, type RaceState } from './RaceTracker';
import { rejoin, secondsBehind } from './rejoin';
import { shareAt } from './lapShare';
import { usualLoss } from './stopLoss';

const NO_GROUPS = () => undefined;

const PACE = 60;
const car = (key: string, more: Partial<SimulatedCar> = {}): SimulatedCar => ({
  key,
  classId: 'fast',
  pace: PACE,
  grid: 1,
  ...more,
});

/** The race at some times, and what was really the case then. */
function follow(race: SimulatedRace, times: readonly number[] = [race.until]) {
  const tracker = new RaceTracker();
  const seen: { state: RaceState; truth: ReadonlyMap<string, number> }[] = [];
  let next = 0;
  for (const { seconds, snapshot, truth } of simulateRace(race)) {
    const state = tracker.push(snapshot);
    if (seconds >= (times[next] ?? Infinity) - 0.01) {
      seen.push({ state, truth });
      next++;
    }
  }

  return seen;
}

const find = (state: RaceState, key: string) =>
  state.cars.find(({ row }) => row.driverKey === key)!;

describe('where the cars are', () => {
  it('is by time once a whole lap has been seen, and by distance until then', () => {
    const [early, late] = follow({ cars: [car('a')], until: 130 }, [40, 130]);

    expect(early!.state.byTime).toBe(false);
    expect(late!.state.byTime).toBe(true);
    expect(find(late!.state, 'a').laps).toBeCloseTo(late!.truth.get('a')!, 2);
    // By distance it would have been this far off.
    const share = late!.truth.get('a')! % 1;
    expect(Math.abs(placeOf(share) - share)).toBeGreaterThan(0.03);
  });

  it('is by time too when a replay goes four times as fast, and an update gets lost', () => {
    const tracker = new RaceTracker();
    const updates = [...simulateRace({ cars: [car('a', { pace: 60.3 })], until: 190 })]
      .filter((_, i) => i % 4 === 0)
      // The one before the line at the start of the only whole lap.
      .filter((update, i, all) => !(update.seconds < 62 && (all[i + 1]?.truth.get('a') ?? 0) >= 1));
    const state = updates.map(({ snapshot }) => tracker.push(snapshot)).at(-1)!;

    expect(state.byTime).toBe(true);
    expect(find(state, 'a').laps).toBeCloseTo(updates.at(-1)!.truth.get('a')!, 1);
  });

  it('never jumps a lap at the line, although the lap counter changes later than the place', () => {
    const tracker = new RaceTracker();
    for (const { seconds, snapshot, truth } of simulateRace({ cars: [car('a')], until: 400 })) {
      const { laps } = find(tracker.push(snapshot), 'a');
      if (seconds > 10) {
        expect(Math.abs(laps! - truth.get('a')!)).toBeLessThan(0.06);
      }
    }
  });

  it('does not say that a car on the grid is almost a lap ahead', () => {
    const [grid] = follow({ cars: [car('a'), car('b', { grid: 3 })], until: 0.5 });

    expect(find(grid!.state, 'b').laps).toBeNull();
  });

  it.each([
    ['a little way back over the line', 0.99],
    ['to the other side of the track', 0.6],
  ])('does not take it for a lap when a car is put %s', (_where, from) => {
    const tracker = new RaceTracker();
    const [last] = [...simulateRace({ cars: [car('a')], until: 62.5 })]
      .map(({ snapshot }) => ({ snapshot, state: tracker.push(snapshot) }))
      .slice(-1);

    // It goes on from there, and over the line.
    let state = last!.state;
    for (let i = 1; i <= 300; i++) {
      const { sessionSeconds, drivers } = last!.snapshot;
      state = tracker.push({
        ...last!.snapshot,
        sessionSeconds: sessionSeconds + i / 10,
        drivers: [{ ...drivers[0]!, trackPositionFraction: (from + i / 600) % 1 }],
      });
    }

    // The circle still goes by the one lap that was driven.
    const { share, pace } = find(state, 'a');
    expect(pace).toBeCloseTo(PACE, 0);
    expect(placeOf(share!)).toBeCloseTo((from + 0.5) % 1, 2);
  });

  it('does not time a lap with a jump in it that nobody saw', () => {
    const tracker = new RaceTracker();
    const [last] = [...simulateRace({ cars: [car('a')], until: 97 })]
      .map(({ snapshot }) => ({ snapshot, state: tracker.push(snapshot) }))
      .slice(-1);

    // Four seconds without the car, which then is most of a lap further on.
    let state = last!.state;
    for (let i = 0; i <= 50; i++) {
      const { sessionSeconds, drivers } = last!.snapshot;
      state = tracker.push({
        ...last!.snapshot,
        sessionSeconds: sessionSeconds + 4 + i / 10,
        drivers: [{ ...drivers[0]!, trackPositionFraction: (0.97 + i / 600) % 1 }],
      });
    }

    expect(find(state, 'a').pace).toBeCloseTo(PACE, 0);
  });

  it('starts again in another room', () => {
    const tracker = new RaceTracker();
    let last: RaceState | null = null;
    for (const { snapshot } of simulateRace({ cars: [car('a')], until: 200 })) {
      last = tracker.push(snapshot);
    }
    expect(last!.byTime).toBe(true);

    const [first] = simulateRace({ cars: [car('b')], until: 0 });
    const state = tracker.push({ ...first!.snapshot, roomId: 'other' });
    expect(state.byTime).toBe(false);
    expect([...state.logs.keys()]).toEqual(['b']);
  });

  it('leaves out cars that have finished or retired', () => {
    const [first] = simulateRace({ cars: [car('a'), car('b')], until: 0 });
    const drivers = first!.snapshot.drivers.map((row) =>
      row.driverKey === 'b' ? { ...row, finishStatus: 2 } : row,
    );

    expect(new RaceTracker().push({ ...first!.snapshot, drivers }).cars).toHaveLength(1);
  });
});

describe('gaps', () => {
  const race = {
    cars: [car('a'), car('b', { grid: 4 }), car('slow', { pace: 75, grid: 6 })],
    until: 500,
  };

  it('are the time since the car in front was here', () => {
    const [{ state } = { state: null! }] = follow(race);

    expect(secondsBehind(find(state, 'b'), find(state, 'a'))).toBeCloseTo(3, 1);
    expect(gapAt(state.logs.get('a')!, state.logs.get('b')!, state.at)).toBeCloseTo(3, 1);
    expect(gapAt(state.logs.get('b')!, state.logs.get('a')!, state.at)).toBeCloseTo(-3, 1);
  });

  it('go on past a whole lap', () => {
    const [{ state, truth } = { state: null!, truth: null! }] = follow(race);
    const slow = truth.get('slow')!;

    // The leader was here this long after its own start, 1 s after the clock did.
    const expected = 500 - (slow * PACE + 1);
    expect(expected).toBeGreaterThan(PACE);
    expect(gapAt(state.logs.get('a')!, state.logs.get('slow')!, state.at)).toBeCloseTo(expected, 0);
  });

  it('have a hole where a car was not in the timing, and are right again after it', () => {
    const missing = [200, 260] as const;
    const [{ state } = { state: null! }] = follow({
      cars: [car('a'), car('b', { grid: 4, missing })],
      until: 500,
    });
    const at = (seconds: number) =>
      gapAt(state.logs.get('a')!, state.logs.get('b')!, START + seconds);

    expect(at(190)).toBeCloseTo(3, 1);
    expect(at(230)).toBeNaN();
    expect(at(300)).toBeCloseTo(3, 1);
  });

  it('are known from the lap that was asked for', () => {
    const [{ state } = { state: null! }] = follow(race);
    const points = gapHistory(state.logs.get('a')!, state.logs.get('b')!, 5, 3);

    expect(points[0]!.lap).toBeCloseTo(5, 1);
    expect(points.length).toBeGreaterThan(50);
    expect(points.every(({ seconds }) => Math.abs(seconds - 3) < 0.2)).toBe(true);
  });
});

describe('the time lost in a stop', () => {
  const others = ['b', 'c', 'd', 'e'].map((key, i) => car(key, { grid: 3 + i }));
  const lossOf = (race: Partial<SimulatedRace>, stopper: Partial<SimulatedCar>) =>
    follow({ cars: [car('a', stopper), ...others], until: 600, ...race })[0]!.state.stops;

  it('is measured from the laps in and out', () => {
    const [stop] = lossOf({}, { stops: [{ lap: 5, seconds: 12 }] });

    expect(stop!.seconds).toBeCloseTo(LANE_SECONDS + 12, 0);
    expect(stop!.classId).toBe('fast');
  });

  it('is not measured from a drive-through', () => {
    expect(lossOf({}, { stops: [{ lap: 5, seconds: 0 }] })).toEqual([]);
  });

  it('is not measured when everybody was slow', () => {
    const yellow = { from: 280, to: 400, speed: 0.6 };
    expect(lossOf({ yellow }, { stops: [{ lap: 5, seconds: 12 }] })).toEqual([]);
  });

  it('is not measured before there is a pace to compare with', () => {
    expect(lossOf({}, { stops: [{ lap: 2, seconds: 12 }] })).toEqual([]);
  });

  it('does not count laps through the pit lane as the pace', () => {
    // Only one ordinary lap between the two.
    const stops = [
      { lap: 2, seconds: 0 },
      { lap: 5, seconds: 12 },
    ];
    expect(lossOf({}, { stops })).toEqual([]);
  });

  it('is not measured when two stops cannot be told apart', () => {
    const stops = [
      { lap: 5, seconds: 12 },
      { lap: 6, seconds: 12 },
    ];
    expect(lossOf({}, { stops })).toEqual([]);
  });

  it('is the middle one of the same class, or of all when that class has not stopped', () => {
    const stops = [30, 26, 27].map((seconds) => ({ classId: 'fast', seconds }));

    expect(usualLoss(stops, 'fast', NO_GROUPS)).toEqual({ seconds: 27, stops: 3 });
    expect(usualLoss([...stops, { classId: 'slow', seconds: 40 }], 'slow', NO_GROUPS)).toEqual({
      seconds: 40,
      stops: 1,
    });
    expect(usualLoss(stops, 'slow', NO_GROUPS)?.seconds).toBe(27);
    expect(usualLoss([], 'fast', NO_GROUPS)).toBeNull();
    const together = () => ({ id: 'fast', name: 'All', size: 2 });
    expect(usualLoss([...stops, { classId: 'slow', seconds: 40 }], 'slow', together)?.stops).toBe(
      4,
    );
  });
});

describe('where a driver comes out', () => {
  /** Thirty cars in two classes, a second apart at the start and drifting. */
  const field = (more: (i: number) => Partial<SimulatedCar> = () => ({})) =>
    Array.from({ length: 30 }, (_, i) =>
      car(`car ${i}`, {
        classId: i < 20 ? 'fast' : 'slow',
        pace: i < 20 ? PACE + i * 0.12 : 66 + (i - 20) * 0.2,
        grid: 1 + i,
        ...more(i),
      }),
    );
  const STOP = 12;
  const LOSS = LANE_SECONDS + STOP;

  it.each([3, 8, 14, 22])('is where car %i really came out', (i) => {
    const cars = field((n) => (n === i ? { stops: [{ lap: 8, seconds: STOP }] } : {}));
    const pace = cars[i]!.pace;
    // Asked just before it goes in, and looked up when it is back on the track.
    const asked = 1 + i + pace * 7.9;
    const back = asked + pace * 0.2 + LOSS;
    const [before, after] = follow({ cars, until: back + 1 }, [asked, back]);
    const key = `car ${i}`;

    const expected = rejoin(before!.state.cars, key, LOSS)!;
    const real = after!.state.cars.find(({ row }) => row.driverKey === key)!;
    const close = expected.change === null ? [] : [expected.change.position];
    expect([expected.position, ...close]).toContain(real.row.position);
    // The others go on at their own pace meanwhile, which is not part of the estimate.
    for (const [next, direction] of [
      [expected.ahead!, 1],
      [expected.behind!, -1],
    ] as const) {
      const { share } = find(after!.state, next.car.row.driverKey);
      const apart = ((direction * (share! - real.share!) + 1.5) % 1) - 0.5;
      const drift = LOSS * Math.abs(1 - pace / next.car.pace!);
      expect(Math.abs(apart * pace - next.seconds)).toBeLessThan(0.7 + 1.5 * drift);
    }
  });

  const still = (key: string, laps: number, more: object = {}) => ({
    row: { ...rowOf(key) },
    share: ((laps % 1) + 1) % 1,
    laps,
    pace: PACE,
    inPit: false,
    stintFrom: null,
    ...more,
  });
  const [first] = simulateRace({ cars: [car('any')], until: 0 });
  const rowOf = (driverKey: string) => ({ ...first!.snapshot.drivers[0]!, driverKey });

  it('goes back over the line', () => {
    const cars = [still('me', 10.1), still('front', 9.9), still('back', 9.5)];
    const result = rejoin(cars, 'me', 30)!;

    expect(result.share).toBeCloseTo(0.6);
    expect(result.position).toBe(2);
    expect(result.ahead).toMatchObject({ car: cars[1], lapsDown: 0 });
    expect(result.ahead!.seconds).toBeCloseTo(18);
    expect(result.behind!.seconds).toBeCloseTo(6);
  });

  it('tells a lapped car from one that is racing for the same place', () => {
    const cars = [still('me', 10.5), still('lapped', 8.9), still('lapping', 11.1)];
    const result = rejoin(cars, 'me', 30)!;

    expect(result.ahead).toMatchObject({ car: cars[2], lapsDown: -1 });
    expect(result.behind).toMatchObject({ car: cars[1], lapsDown: 1 });
  });

  it('counts a car in the pit lane as behind, and says what happens if it is not', () => {
    const cars = [still('me', 10.5), still('pitting', 10.2, { inPit: true })];

    expect(rejoin(cars, 'me', 30)).toMatchObject({ position: 1, worst: 2 });
    // Already ahead, and it has less of its stop left.
    const ahead = [still('me', 10.5), still('pitting', 10.7, { inPit: true })];
    expect(rejoin(ahead, 'me', 30)).toMatchObject({ position: 2, worst: 2 });
  });

  it('says how much shorter a stop has to be for another position', () => {
    const cars = [still('me', 10.5), still('close', 10.02)];
    const { position, change } = rejoin(cars, 'me', 30)!;

    expect(position).toBe(2);
    expect(change!.position).toBe(1);
    expect(change!.seconds).toBeCloseTo(-1.2, 0);
    expect(rejoin([still('me', 10.5), still('far', 10.2)], 'me', 30)!.change).toBeNull();
  });

  it('is unknown for a car in the pits, or one that cannot be placed', () => {
    expect(rejoin([still('me', 10.5, { inPit: true })], 'me', 30)).toBeNull();
    expect(rejoin([still('me', 10.5, { laps: null })], 'me', 30)).toBeNull();
    expect(rejoin([still('me', 10.5, { pace: null })], 'me', 30)).toBeNull();
    expect(rejoin([], 'me', 30)).toBeNull();
  });

  describe('how far there is to go', () => {
    const leader = still('leader', 10.5);

    it('is the rest of the laps for the leader', () => {
      expect(lapsToGo([leader], 'leader', { laps: 30 })).toBeCloseTo(19.5);
    });

    it('is a lap less for a car that will have been lapped', () => {
      const lapped = still('me', 9.4);
      expect(lapsToGo([leader, lapped], 'me', { laps: 30 })).toBeCloseTo(19.6);
    });

    it('is until the leader finishes the lap on which the time runs out', () => {
      const end = { secondsRemaining: 5 * PACE, extraLap: false };
      expect(lapsToGo([leader], 'leader', end)).toBeCloseTo(5.5);
      expect(lapsToGo([leader], 'leader', { ...end, extraLap: true })).toBeCloseTo(6.5);
    });

    it('is never less than nothing', () => {
      expect(lapsToGo([still('me', 30.2)], 'me', { laps: 30 })).toBe(0);
    });
  });
});

describe('the end', () => {
  const { snapshot } = [...simulateRace({ cars: [car('a'), car('b')], until: 1 })][0]!;
  const finished = {
    ...snapshot,
    drivers: snapshot.drivers.map((row) =>
      row.driverKey === 'a' ? { ...row, finishStatus: 1 } : row,
    ),
  };
  const without = { ...snapshot, drivers: snapshot.drivers.filter((row) => row.driverKey !== 'a') };

  it('has been when the only one who had finished has left', () => {
    const tracker = new RaceTracker();
    expect(tracker.push(snapshot)).toMatchObject({ flagged: false, over: false });
    expect(tracker.push(finished)).toMatchObject({ flagged: true, over: true });
    expect(tracker.push(without)).toMatchObject({ flagged: false, over: true });
  });

  it('is not that of the session before', () => {
    const tracker = new RaceTracker();
    tracker.push(finished);
    expect(tracker.push({ ...snapshot, roomId: 'another' }).over).toBe(false);

    tracker.push(finished);
    tracker.reset();
    expect(tracker.push(snapshot).over).toBe(false);
  });
});

describe('the share of the lap', () => {
  it('is the distance when no lap is known', () => {
    expect(shareAt(null, 0.3)).toBe(0.3);
  });
});
