import type { TowerRow, TowerSnapshotMessage } from '../live/contracts';
import { CarTracker, paceOf, type PlaceLog } from './CarTracker';
import { shareAt, type LapShare } from './lapShare';
import { RaceBook, type RaceStory } from './RaceBook';
import { SectorFlags, type SectorFlag } from './SectorFlags';
import { stopLoss, type MeasuredStop } from './stopLoss';

/** One car in the race, as the circle and the gaps need it. */
export interface RaceCar {
  readonly row: TowerRow;
  /** How much of the lap's time has gone, 0 to 1. Null when the simulator reports no place. */
  readonly share: number | null;
  /** Whole laps and {@link share}. Null while it is not certain which lap the car is on. */
  readonly laps: number | null;
  /** Seconds a normal lap takes. */
  readonly pace: number | null;
  readonly inPit: boolean;
  /** The first lap since the car last left the pits, or null when that has not been seen. */
  readonly stintFrom: number | null;
}

/** The race after one timing update. Never changes, except that the logs grow. */
export interface RaceState {
  /** Seconds the session has been going on. */
  readonly at: number;
  /** In the order of the timing. Cars that have finished or retired are left out. */
  readonly cars: readonly RaceCar[];
  /** Whether somebody has finished. Everybody else then does so the next time they cross the line. */
  readonly flagged: boolean;
  /** Whether somebody has ever finished. Over is over, also when the only one who had finished has left. */
  readonly over: boolean;
  /** Whether the circle is by time. Until a whole lap has been seen it is by distance. */
  readonly byTime: boolean;
  /** The sectors under yellow and those that have just cleared, with their parts of the circle. */
  readonly flags: readonly SectorFlag[];
  readonly stops: readonly MeasuredStop[];
  readonly logs: ReadonlyMap<string, PlaceLog>;
  readonly story: RaceStory;
}

const RUNNING = 0;
const UNKNOWN = -1;
const FINISHED = 1;

export const isRunning = (row: TowerRow): boolean =>
  row.finishStatus === RUNNING || row.finishStatus === UNKNOWN;

/** Works out what the timing does not say: who is where in time, how fast, and what a stop costs. */
export class RaceTracker {
  private readonly trackers = new Map<string, CarTracker>();
  private readonly logs = new Map<string, PlaceLog>();
  private readonly flags = new SectorFlags();
  private readonly book = new RaceBook();
  private share: LapShare | null = null;
  private stops: readonly MeasuredStop[] = [];
  private roomId: string | null = null;
  private over = false;

  push({ roomId, sessionSeconds: at, drivers, sectors }: TowerSnapshotMessage): RaceState {
    if (roomId !== this.roomId) {
      this.reset();
      this.roomId = roomId;
    }

    const running = drivers.filter(isRunning);
    for (const row of running) {
      this.follow(at, row);
    }

    const flags = this.flags.push(at, sectors ?? []);
    this.book.push(at, drivers, flags);
    const flagged = drivers.some((row) => row.finishStatus === FINISHED);
    this.over ||= flagged;

    return {
      at,
      cars: running.map((row) => this.describe(row)),
      flagged,
      over: this.over,
      byTime: this.share !== null,
      flags: flags.map((flag) => this.onCircle(flag)),
      stops: this.stops,
      logs: this.logs,
      story: this.book.story,
    };
  }

  reset(): void {
    this.trackers.clear();
    this.logs.clear();
    this.flags.reset();
    this.book.reset();
    this.share = null;
    this.stops = [];
    this.roomId = null;
    this.over = false;
  }

  private onCircle(flag: SectorFlag): SectorFlag {
    if (flag.part === null) {
      return flag;
    }

    const { from, to } = flag.part;
    return {
      ...flag,
      part: {
        from: shareAt(this.share, from),
        to: to > 1 ? 1 + shareAt(this.share, to - 1) : shareAt(this.share, to),
      },
    };
  }

  private follow(at: number, row: TowerRow): void {
    let tracker = this.trackers.get(row.driverKey);
    if (tracker === undefined) {
      tracker = new CarTracker();
      this.trackers.set(row.driverKey, tracker);
      this.logs.set(row.driverKey, tracker.log);
    }

    const line = tracker.push(at, row);
    if (tracker.leftPits !== null) {
      this.book.leftPits(at, row, tracker.leftPits);
    }
    if (line === null) {
      return;
    }

    // The fastest lap is the one with the least traffic and the fewest mistakes in it.
    if (line.share !== null && line.share.seconds < (this.share?.seconds ?? Infinity)) {
      this.share = line.share;
    }

    if (line.visit !== null) {
      const others = [...this.trackers.values()].filter((other) => other !== tracker);
      const seconds = stopLoss(
        line.visit,
        others.map((other) => other.laps),
      );
      if (seconds !== null) {
        this.stops = [...this.stops, { classId: row.simCarClassId ?? null, seconds }];
      }
    }
  }

  private describe(row: TowerRow): RaceCar {
    const tracker = this.trackers.get(row.driverKey)!;
    const fraction = row.trackPositionFraction;
    const share =
      typeof fraction === 'number' ? shareAt(this.share, ((fraction % 1) + 1) % 1) : null;

    return {
      row,
      share,
      laps: share === null || tracker.completed === null ? null : tracker.completed + share,
      pace:
        paceOf(tracker.laps) ??
        (row.bestLapMs == null ? (this.share?.seconds ?? null) : row.bestLapMs / 1000),
      inPit: row.inPitLane === true,
      stintFrom: tracker.leftPitsOn,
    };
  }
}
