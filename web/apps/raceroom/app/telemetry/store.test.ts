import type {
  CarFrameMessage,
  LapHistoryMessage,
} from '@race-intelligence/shared/live/contracts.ts';
import { describe, expect, it, vi } from 'vitest';
import { carFrame } from '../testing/carFrame';
import { fastFrame } from '../testing/fastFrame';
import { slowFrame } from '../testing/slowFrame';
import type { FocusFrame } from './contracts';
import type { RaceRoomSample } from './channels.gen';
import { MOST_HAPPENINGS, RaceRoomStore } from './store';

const ME = 'me';
const OTHER = 'other';

/** The store refuses frames of anybody who is not followed. */
function following(...driverKeys: string[]): RaceRoomStore {
  const store = new RaceRoomStore();
  store.setFollowedDrivers(driverKeys);
  return store;
}

const fast = (values: Partial<FocusFrame> = {}) => carFrame('Fast', fastFrame(values));
const slow = (sample: RaceRoomSample, driverKey = ME) => slowFrame(driverKey, sample);

/** The same frame, that came at this time of the session. */
const at = (sessionSeconds: number, frame: CarFrameMessage): CarFrameMessage => ({
  ...frame,
  sessionSeconds,
});

const tyres = (lapNumber: number, worn: number) =>
  slow({ lapNumber, tyreWearFl: worn, tyreWearFr: worn + 0.01, tyreWearRl: worn + 0.02 });

const laps = (...lapTimesMs: number[]): LapHistoryMessage => ({
  type: 'lapHistory',
  roomId: 'room',
  driverKey: ME,
  truncated: false,
  laps: lapTimesMs.map((lapTimeMs, i) => ({ lapNumber: i + 1, lapTimeMs, sectorMs: [] })),
});

describe('the telemetry of the followed cars', () => {
  /** A React render for each of 60 frames a second is what the store is built to avoid. */
  it('never tells React about a fast frame', () => {
    const store = following(ME);
    const told = vi.fn();
    store.subscribe(told);

    for (let lapNumber = 1; lapNumber <= 200; lapNumber++) {
      store.apply(fast({ lapNumber }));
    }

    expect(told).not.toHaveBeenCalled();
    expect(store.frameFor(ME)?.lapNumber).toBe(200);
  });

  it('is only of those who are followed', () => {
    const store = following(ME);
    store.apply(fast({ driverKey: OTHER }));
    store.apply(slow({ damageEngine: 1 }, OTHER));

    expect(store.frameFor(OTHER)).toBeNull();
    expect(store.getSlowFrames()).toEqual({});
  });

  it('is only dropped for the driver that went away', () => {
    const store = following(ME, OTHER);
    for (const driverKey of [ME, OTHER]) {
      store.apply(fast({ driverKey }));
      store.apply(slow({ damageEngine: 0.5 }, driverKey));
    }

    store.setFollowedDrivers([OTHER]);

    expect(store.frameFor(ME)).toBeNull();
    expect(store.frameFor(OTHER)).not.toBeNull();
    expect(Object.keys(store.getSlowFrames())).toEqual([OTHER]);
  });

  /** Old values would be shown as the current ones. */
  it('is not shown during an outage, and comes back by itself', () => {
    const store = following(ME);
    store.apply(fast());
    store.apply(slow({ damageEngine: 0.5 }));
    const told = vi.fn();
    store.subscribe(told);

    store.interruptFocus();

    expect(store.frameFor(ME)).toBeNull();
    expect(store.getSlowFrames()).toEqual({});
    expect(told).toHaveBeenCalled();

    store.apply(fast({ throttle: 0.25 }));
    expect(store.frameFor(ME)?.throttle).toBe(0.25);
  });

  const timing = (store: RaceRoomStore, sessionSeconds: number) =>
    store.apply({
      type: 'towerSnapshot',
      roomId: 'room',
      capturedAtUtc: '2026-12-30T12:00:00Z',
      sessionSeconds,
      ageSeconds: 0,
      drivers: [],
      sectors: [],
    });

  /** Another collector takes over the timing a few seconds after the first one has gone. */
  it('stays while it comes, also when the timing was gone for longer', () => {
    const store = following(ME);
    timing(store, 100);
    store.apply(at(100, slow({ damageEngine: 0.5 })));
    store.apply(at(100, fast()));

    timing(store, 110);

    expect(store.frameFor(ME)).not.toBeNull();
    expect(Object.keys(store.getSlowFrames())).toEqual([ME]);
  });

  /** The driver sits in the garage or watches somebody else, and the race goes on. */
  it('is not shown any more when only the timing goes on', () => {
    const store = following(ME);
    timing(store, 100);
    store.apply(at(100, fast()));
    store.apply(at(100, slow({ damageEngine: 0.5 })));

    // A paused replay sends the same moment again and again.
    for (let i = 0; i < 100; i++) {
      timing(store, 100);
    }
    timing(store, 105);
    expect(store.frameFor(ME)).not.toBeNull();
    expect(Object.keys(store.getSlowFrames())).toEqual([ME]);
    expect(store.lapsFor(ME).recent.time).toHaveLength(1);

    timing(store, 105.1);
    expect(store.frameFor(ME)).toBeNull();
    expect(store.getSlowFrames()).toEqual({});
    // The chart of the last seconds would show the pedals as they were. The lap can go on.
    expect(store.lapsFor(ME).recent.time).toEqual([]);
    expect(store.lapsFor(ME).running).not.toBeNull();

    store.apply(at(105.1, fast({ throttle: 0.25 })));
    timing(store, 105.2);
    expect(store.frameFor(ME)?.throttle).toBe(0.25);
  });

  const timed = (sessionSeconds: number, secondsRemaining: number, driverKey = ME) =>
    carFrame(
      'Slow',
      {
        driverKey,
        capturedAtUtc: '2026-12-30T12:00:00Z',
        sample: { damageEngine: 0.5 },
        operatingWindows: [],
        clock: { secondsRemaining, extraLap: false },
      },
      sessionSeconds,
    );

  /** The hub sends the last slow frame again, whatever has happened since. The driver is in the garage. */
  it('is not shown when an old one is all there is, but its clock counts from then', () => {
    const store = following(ME);
    timing(store, 100);
    store.apply(timed(100, 300));
    timing(store, 160);
    expect(store.raceClock()?.secondsRemaining).toBe(240);

    store.setFollowedDrivers([]);
    store.setFollowedDrivers([ME]);
    store.apply(timed(100, 300));
    expect(store.getSlowFrames()).toEqual({});
    expect(store.raceClock()?.secondsRemaining).toBe(240);

    // The same for a page that is opened only now.
    const late = following(ME);
    timing(late, 160);
    late.apply(timed(100, 300));
    expect(late.getSlowFrames()).toEqual({});
    expect(late.raceClock()?.secondsRemaining).toBe(240);
  });

  /** A replay at four times the speed has a slow frame every four seconds, and none in a pause. */
  it('is shown when it is from a moment ago, but not for longer than a new one', () => {
    const store = following(ME);
    timing(store, 100);
    store.apply(timed(96, 300));

    expect(Object.keys(store.getSlowFrames())).toEqual([ME]);
    expect(store.raceClock()?.secondsRemaining).toBe(296);

    timing(store, 100.5);
    timing(store, 101);
    expect(Object.keys(store.getSlowFrames())).toEqual([ME]);
    timing(store, 101.6);
    expect(store.getSlowFrames()).toEqual({});
  });

  /** The hub sends the last slow frame to somebody who begins to follow, and the fast ones don't wait for it. */
  it.each([false, true])('is as new as the newest frame (timing in between: %s)', (between) => {
    const store = following(ME);
    timing(store, 100);
    store.apply(at(100, fast()));
    if (between) {
      timing(store, 100.1);
    }
    store.apply(timed(96, 300));

    timing(store, 100.2);
    timing(store, 104);
    expect(store.frameFor(ME)).not.toBeNull();
    timing(store, 105.5);
    expect(store.frameFor(ME)).toBeNull();
  });

  /** A replay is in the same room when the hub was started again. */
  it('is taken again when the hub counts the session from the beginning', () => {
    const store = following(ME);
    timing(store, 600);
    store.apply(timed(600, 180));
    timing(store, 600.1);

    timing(store, 1);
    expect(store.raceClock()).toBeNull();
    store.apply(timed(1, 169));

    expect(store.raceClock()?.secondsRemaining).toBe(169);
    timing(store, 1.1);
    timing(store, 7);
    expect(store.getSlowFrames()).toEqual({});
  });

  /** The time that is left can have been put right by the game since. */
  it.each([100, 148])(
    'does not take the clock of %s when another car has said it later',
    (then) => {
      const store = following(OTHER);
      timing(store, 150);
      store.apply(timed(150, 260, OTHER));
      store.setFollowedDrivers([ME]);

      store.apply(timed(then, 300));

      expect(store.raceClock()?.secondsRemaining).toBe(260);
    },
  );

  it('keeps the clock when a car does not say it', () => {
    const store = following(ME);
    timing(store, 100);
    store.apply(timed(100, 300));

    store.apply(at(100, slow({ damageEngine: 0.5 })));

    expect(store.raceClock()?.secondsRemaining).toBe(300);
  });

  /** That one tells why there is nothing to see. */
  it('leaves the message that a driver has no telemetry when only an old one comes', () => {
    const store = following(ME);
    timing(store, 160);
    store.apply({ type: 'error', code: 'noTelemetryForDriver', message: 'none', driverKey: ME });

    store.apply(timed(100, 300));

    expect(store.getLastError()).not.toBeNull();
  });

  /** `useSyncExternalStore` compares by identity. */
  it('is the same object until there is a new one', () => {
    const store = following(ME);
    store.apply(slow({ damageEngine: 0.5 }));
    const first = store.getSlowFrames()[ME];
    expect(store.getSlowFrames()[ME]).toBe(first);

    store.apply(slow({ damageEngine: 0.5 }));
    expect(store.getSlowFrames()[ME]).not.toBe(first);
  });
});

describe('what a lap cost', () => {
  /** Laps 1 to 3 are driven, with this much left at the end of each. */
  function driven() {
    const store = following(ME);
    [40, 37.5, 35].forEach((fuelLeftLiters, i) => {
      store.apply(fast({ lapNumber: i + 1, fuelLeftLiters }));
      store.apply(tyres(i + 1, (i + 1) / 4));
    });
    store.apply(laps(90_000, 90_500));
    return store;
  }

  it('is the difference in fuel, and unknown for the first one seen', () => {
    const [first, second] = driven().getLapSummaries()[ME]!;

    expect(first).toMatchObject({ fuelLeftLiters: 40, fuelUsedLiters: null });
    expect(second).toMatchObject({ fuelLeftLiters: 37.5, fuelUsedLiters: 2.5 });
  });

  it('is known although the lap time came first', () => {
    const store = driven();
    store.apply(laps(90_000, 90_500, 91_000));
    const before = store.getLapSummaries()[ME];
    expect(before?.[2]?.fuelUsedLiters).toBeNull();

    store.apply(fast({ lapNumber: 4, fuelLeftLiters: 32.5 }));

    expect(store.getLapSummaries()[ME]).not.toBe(before);
    expect(store.getLapSummaries()[ME]?.[2]?.fuelUsedLiters).toBe(2.5);
  });

  it('has the tyres as they were when it ended', () => {
    expect(
      driven()
        .getLapSummaries()
        [ME]?.map(({ tyreWear }) => tyreWear),
    ).toEqual([
      [0.25, 0.26, 0.27, null],
      [0.5, 0.51, 0.52, null],
    ]);
  });

  it.each([
    ['earlier', 2],
    ['later', 4],
  ])('is not said to have the tyres of a lap that was %s', (_, lapNumber) => {
    const store = driven();
    store.apply(tyres(lapNumber, 0.9));
    store.apply(fast({ lapNumber: 4 }));
    store.apply(laps(90_000, 90_500, 91_000));

    expect(store.getLapSummaries()[ME]?.[2]?.tyreWear).toBeNull();
  });

  it('is unknown when the lap ended during an outage', () => {
    const store = driven();
    store.interruptFocus();
    // The tyres are sent again at once, and they are those of lap 4.
    store.apply(tyres(4, 0.01));
    store.apply(fast({ lapNumber: 4, fuelLeftLiters: 32.5 }));
    store.apply(laps(90_000, 90_500, 91_000));

    expect(store.getLapSummaries()[ME]?.[2]).toMatchObject({
      fuelLeftLiters: null,
      tyreWear: null,
    });
  });
});

describe('how a car has been', () => {
  /** A viewer gets the last slow frame at once, and can be gone before the first fast one. */
  it('has a hole while nobody followed it, also when only a slow frame came', () => {
    const store = following(ME);
    const at = (place: number, fuelLeft: number) =>
      slowFrame(
        ME,
        { lapNumber: 1, trackPositionFraction: place, fuelLeft },
        { capturedAtUtc: `2026-08-16T12:00:0${place * 10}Z` },
      );
    store.apply(at(0.2, 40));
    store.setFollowedDrivers([OTHER]);
    store.setFollowedDrivers([ME]);
    store.apply(at(0.6, 39));

    expect(store.carFor(ME).samples.channels.fuelLeft).toEqual([40, NaN, 39]);
  });
});

describe('what has happened to a car', () => {
  const said = (store: RaceRoomStore) =>
    (store.getHappenings()[ME] ?? []).map(({ what, lap }) => [what, lap]);

  it('is what has gone up since the frame before', () => {
    const store = following(ME);
    // Already out when the viewer arrives, so not something that just happened.
    store.apply(slow({ flagBlue: 1, incidentPoints: 4, lapNumber: 7 }));
    expect(said(store)).toEqual([]);

    store.apply(slow({ flagBlue: 1, incidentPoints: 6, lapNumber: 7 }));
    store.apply(slow({ flagBlue: 0, incidentPoints: 6, lapNumber: 8 }));
    store.apply(slow({ flagBlue: 1, incidentPoints: 6, lapNumber: 8 }));
    expect(said(store)).toEqual([
      ['Incident points', 7],
      ['Blue flag', 8],
    ]);
  });

  it('leaves out what the timing already says, and what is used on every lap', () => {
    const store = following(ME);
    store.apply(slow({ flagYellow: 0, flagGreen: 0, flagCheckered: 0, drsEngaged: 0 }));
    store.apply(slow({ flagYellow: 1, flagGreen: 1, flagCheckered: 1, drsEngaged: 1 }));

    expect(said(store)).toEqual([]);
  });

  it('is not what went up while somebody else was followed', () => {
    const store = following(ME);
    store.apply(slow({ incidentPoints: 4 }));
    store.setFollowedDrivers([OTHER]);
    store.setFollowedDrivers([ME]);
    store.apply(slow({ incidentPoints: 6 }));
    expect(said(store)).toEqual([]);
  });

  it('is kept through an outage, and starts empty in the next room', () => {
    const store = following(ME);
    store.apply(slow({ flagBlue: 0 }));
    store.apply(slow({ flagBlue: 1 }));

    store.interruptFocus();
    expect(said(store)).toHaveLength(1);

    const told = vi.fn();
    store.subscribe(told);
    store.resetFocus();
    expect(told).toHaveBeenCalled();
    expect(said(store)).toEqual([]);

    store.setFollowedDrivers([ME]);
    store.apply(slow({ flagBlue: 2 }));
    expect(said(store)).toEqual([]);
  });

  it('does not grow without end', () => {
    const store = following(ME);
    for (let incidentPoints = 0; incidentPoints <= MOST_HAPPENINGS + 5; incidentPoints++) {
      store.apply(slow({ incidentPoints }));
    }

    expect(said(store)).toHaveLength(MOST_HAPPENINGS);
  });
});
