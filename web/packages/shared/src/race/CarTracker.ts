import type { TowerRow } from '../live/contracts';
import { lapShare, type LapShare } from './lapShare';
import { median } from './median';

/** One lap, timed here from line to line, so that it exists for every car and also when it is not valid. */
export interface SeenLap {
  readonly seconds: number;
  readonly endedAt: number;
  /** The car was in the pit lane at some point of it. */
  readonly pit: boolean;
  /** From a standing start, so it says nothing about pace. */
  readonly first: boolean;
}

/** One time through the pit lane. */
export interface PitVisit {
  /** The laps it touched, from the one the car came in on to the one it left on. */
  readonly laps: readonly SeenLap[];
  readonly before: readonly SeenLap[];
  /** The car stood still, and it was not for a penalty. */
  readonly stopped: boolean;
}

/** From one end of the pit lane to the other. */
export interface PitStay {
  readonly from: number;
  /** Whether it stood still. */
  readonly stood: boolean;
  /** The lap it came in on. Null when that is not certain. */
  readonly lap: number | null;
}

/** Where a car has been, about once a second. Progress is whole laps and the distance into this one. */
export interface PlaceLog {
  readonly at: readonly number[];
  readonly progress: readonly number[];
}

/** A drop in the fraction larger than this is the start line. */
const WRAP = 0.5;
/** This far from the line, the lap counter and the place can no longer disagree about which lap it is. */
const SURE = 0.1;
/** Seconds without an update after which a car can have crossed the line unseen. */
const LOST_SECONDS = 5;
/** Laps a second that no car can drive, not even on the shortest layout. */
const JUMP = 0.1;
/** The same for a car whose laps are known: this many times its average speed. */
const JUMP_PACE = 3;
/** What a place may be off by, in laps. */
const JUMP_SLACK = 0.02;
/** Longer than this between two updates, and the moment on the line is a guess. */
const LINE_SECONDS = 1;
/** Samples to keep from the other side of the line. */
const EDGE = 3;
const PACE_LAPS = 5;
const LOG_SECONDS = 1;
/** Two hours. */
const LOG_LENGTH = 7200;
/** Slower than this, in laps a second, is standing still: about 1 m/s. */
const STANDING = 0.0002;
const STOP_SECONDS = 1.5;

/** Whether it says something about the pace. The others are from the grid, or through the pit lane. */
export const isOrdinary = (lap: SeenLap): boolean => !lap.pit && !lap.first;

/** The median of the last ordinary laps. Null until there has been one. */
export function paceOf(laps: readonly SeenLap[]): number | null {
  return median(
    laps
      .filter(isOrdinary)
      .slice(-PACE_LAPS)
      .map((lap) => lap.seconds),
  );
}

/** Follows one car through the timing updates. */
export class CarTracker {
  readonly laps: SeenLap[] = [];
  readonly log = { at: [] as number[], progress: [] as number[] };

  /** Laps completed, by the place on the track. Null while it is not certain. */
  completed: number | null = null;
  /** The lap on which the car last left the pit lane, or null when that has not been seen. */
  leftPitsOn: number | null = null;

  /** Set in the update in which the car came out of the pit lane, if it was also seen to go in. */
  leftPits: PitStay | null = null;

  private at = Number.NaN;
  private fraction: number | null = null;
  private crossedAt: number | null = null;
  private quickest: number | null = null;

  private pitThisLap = false;
  private inPit = false;
  private visits = 0;
  private standing = 0;
  private penalties = 0;
  private stopped = false;
  private stay: PitStay | null = null;

  private time: number[] = [];
  private place: number[] = [];

  /** Whole laps and the distance into this one. Null when either is unknown. */
  get progress(): number | null {
    return this.completed === null || this.fraction === null
      ? null
      : this.completed + this.fraction;
  }

  /**
   * Takes in one update.
   *
   * @returns What was learned at the line, or null when the car did not just cross it.
   */
  push(at: number, row: TowerRow): { share: LapShare | null; visit: PitVisit | null } | null {
    this.leftPits = null;
    const fraction = row.trackPositionFraction;
    if (typeof fraction !== 'number' || at <= this.at) {
      return null;
    }

    const place = ((fraction % 1) + 1) % 1;
    const previous = this.fraction;
    const previousAt = this.at;
    this.at = at;
    this.fraction = place;

    const moved = previous === null ? 0 : place - previous;
    const limit = this.quickest === null ? JUMP : Math.min(JUMP, JUMP_PACE / this.quickest);
    const jumped =
      Math.min(Math.abs(moved), 1 - Math.abs(moved)) > limit * (at - previousAt) + JUMP_SLACK;
    const lost = previous === null || at - previousAt > LOST_SECONDS || jumped;
    const back = !lost && moved > WRAP;
    if (lost) {
      this.completed = null;
    }
    // What came before is not part of the lap it is on now.
    if (lost || back) {
      this.crossedAt = null;
      this.time = [];
      this.place = [];
    }

    let line = null;
    if (!lost && moved < -WRAP) {
      line = this.cross(previousAt, previous, at, place);
    } else if (back && this.completed !== null) {
      this.completed--;
    }

    // The counter and the place do not change in the same update, so near the line the place decides.
    // That is also why a car on the grid is not almost a lap ahead.
    if (place > SURE && place < 1 - SURE) {
      this.completed = row.completedLaps ?? null;
    }

    this.time.push(at);
    this.place.push(place);
    this.followPits(row, lost ? 0 : at - previousAt, Math.abs(moved));
    this.write();

    return line;
  }

  private cross(previousAt: number, previous: number, at: number, place: number) {
    const share = previous === 1 && place === 0 ? 0 : (1 - previous) / (1 - previous + place);
    const crossedAt =
      at - previousAt > LINE_SECONDS ? null : previousAt + share * (at - previousAt);

    this.time.push(at);
    this.place.push(place);
    const curve = this.pitThisLap ? null : lapShare({ time: this.time, fraction: this.place });
    this.time = this.time.slice(-EDGE - 1, -1);
    this.place = this.place.slice(-EDGE - 1, -1);

    let visit: PitVisit | null = null;
    if (crossedAt !== null && this.crossedAt !== null) {
      this.laps.push({
        seconds: crossedAt - this.crossedAt,
        endedAt: crossedAt,
        pit: this.pitThisLap,
        first: this.completed === 0,
      });
      this.quickest = Math.min(this.quickest ?? Infinity, crossedAt - this.crossedAt);
      visit = this.inPit || !this.pitThisLap ? null : this.finishVisit();
    } else {
      this.visits = 0;
    }

    this.crossedAt = crossedAt;
    this.pitThisLap = this.inPit;
    if (this.completed !== null) {
      this.completed++;
    }

    return { share: curve, visit };
  }

  /** The laps of the visit that has just ended. Two visits in a row cannot be told apart, so neither counts. */
  private finishVisit(): PitVisit | null {
    let first = this.laps.length;
    while (first > 0 && this.laps[first - 1]!.pit) {
      first--;
    }

    const { visits } = this;
    this.visits = 0;

    return visits === 1
      ? {
          laps: this.laps.slice(first),
          before: this.laps.slice(0, first),
          stopped: this.stopped,
        }
      : null;
  }

  private followPits(row: TowerRow, seconds: number, moved: number): void {
    const inPit = row.inPitLane === true;
    // What it did meanwhile, nobody saw.
    if (seconds === 0) {
      this.stay = null;
    }
    if (inPit && !this.inPit) {
      this.stay =
        seconds > 0
          ? {
              from: this.at,
              stood: false,
              lap: this.completed === null ? null : this.completed + 1,
            }
          : null;
      this.visits++;
      this.stopped = false;
      this.standing = 0;
      this.penalties = row.penaltyCount ?? 0;
    }

    if (inPit) {
      this.pitThisLap = true;
      this.standing = seconds > 0 && moved / seconds < STANDING ? this.standing + seconds : 0;
      this.stopped ||= this.standing >= STOP_SECONDS && this.penalties === 0;
      if (this.stay !== null && this.standing >= STOP_SECONDS) {
        this.stay = { ...this.stay, stood: true };
      }
    } else if (this.inPit) {
      this.leftPitsOn = this.completed === null ? null : this.completed + 1;
      this.leftPits = this.stay;
      this.stay = null;
    }

    this.inPit = inPit;
  }

  private write(): void {
    const { progress } = this;
    const { at, progress: places } = this.log;
    if (progress === null) {
      return;
    }

    // The newest place is always there, and takes the place of the one before it until a second has gone.
    if (at.length > 1 && at.at(-1)! - at.at(-2)! < LOG_SECONDS) {
      at.pop();
      places.pop();
    }

    at.push(this.at);
    places.push(progress);
    if (at.length > LOG_LENGTH * 1.1) {
      at.splice(0, at.length - LOG_LENGTH);
      places.splice(0, places.length - LOG_LENGTH);
    }
  }
}
