import type { TowerRow, TowerSnapshotMessage } from '../live/contracts';

export interface SimulatedCar {
  readonly key: string;
  readonly classId: string;
  /** Seconds a lap. */
  readonly pace: number;
  /** Seconds behind the line at the start. */
  readonly grid: number;
  /** Comes in at the end of this lap and stands still for this long. Zero is a drive-through. */
  readonly stops?: readonly { readonly lap: number; readonly seconds: number }[];
  /** Not in the timing between these two times. */
  readonly missing?: readonly [number, number];
}

export interface SimulatedRace {
  readonly cars: readonly SimulatedCar[];
  /** Everybody drives at this share of their speed between these two times. */
  readonly yellow?: { readonly from: number; readonly to: number; readonly speed: number };
  readonly until: number;
}

/** Seconds that driving through the pit lane takes longer than staying on the track. */
export const LANE_SECONDS = 15;
/** The session has been going on for a while when the race starts. */
export const START = 1000;

const STEP = 0.1;
const LANE_FROM = 0.95;
const LANE_TO = 0.05;
const BOX = 0.02;

/** Where on the track a car is, by the share of the lap's time that has gone. Corners are slow. */
export const placeOf = (share: number): number => share + 0.05 * Math.sin(4 * Math.PI * share);

/** A race with corners, pit stops, lapped cars and a lap counter that changes a little late. */
export function* simulateRace({ cars, yellow, until }: SimulatedRace): Generator<{
  readonly seconds: number;
  readonly snapshot: TowerSnapshotMessage;
  /** Laps driven by time, which is what the calculation has to find out. */
  readonly truth: ReadonlyMap<string, number>;
}> {
  const states = cars.map((car) => ({
    car,
    laps: -car.grid / car.pace,
    counted: 0,
    stood: 0,
    lineAt: null as number | null,
    best: null as number | null,
  }));

  for (let tick = 0; tick * STEP <= until; tick++) {
    const seconds = tick * STEP;
    const rows = states.map((state): TowerRow & { laps: number } => {
      const { car } = state;
      const lap = Math.floor(state.laps);
      const share = state.laps - lap;
      // The lane goes over the line, so the lap of the stop is the one that is about to end or just has.
      const stop = car.stops?.find(({ lap: at }) =>
        share >= LANE_FROM ? at === lap + 1 : share < LANE_TO && at === lap,
      );
      const slow = yellow !== undefined && seconds >= yellow.from && seconds < yellow.to;
      let speed = (slow ? yellow.speed : 1) / car.pace;

      if (stop !== undefined) {
        const lane = (LANE_TO + 1 - LANE_FROM) * car.pace;
        speed /= (lane + LANE_SECONDS) / lane;
        if (share >= BOX && share < LANE_TO && state.stood < stop.seconds) {
          speed = 0;
          state.stood += STEP;
        }
      } else {
        state.stood = 0;
      }

      const row = {
        driverKey: car.key,
        displayName: car.key,
        isComputer: false,
        simCarClassId: car.classId,
        completedLaps: state.counted,
        trackPositionFraction: placeOf(share),
        inPitLane: stop !== undefined,
        currentSectorMs: [],
        previousSectorMs: [],
        bestSectorMs: [],
        bestLapMs: state.best,
        pitLaneState: 0,
        pitStopStatus: -1,
        finishStatus: 0,
        tier: 'Observed' as const,
        laps: state.laps,
      };

      state.counted = Math.max(0, lap);
      state.laps += speed * STEP;
      if (Math.floor(state.laps) > lap) {
        if (state.lineAt !== null) {
          const took = Math.round((seconds - state.lineAt) * 1000);
          state.best = Math.min(state.best ?? Infinity, took);
        }
        state.lineAt = seconds;
      }

      return row;
    });

    const ordered = [...rows].sort((a, b) => b.laps - a.laps);
    yield {
      seconds,
      truth: new Map(rows.map((row) => [row.driverKey, row.laps])),
      snapshot: {
        type: 'towerSnapshot',
        roomId: 'room',
        capturedAtUtc: '2026-01-01T12:00:00Z',
        sessionSeconds: START + seconds,
        drivers: ordered
          .map(({ laps: _laps, ...row }, i) => ({ ...row, position: i + 1 }))
          .filter(({ driverKey }) => {
            const missing = cars.find((car) => car.key === driverKey)!.missing;
            return missing === undefined || seconds < missing[0] || seconds >= missing[1];
          }),
      },
    };
  }
}
