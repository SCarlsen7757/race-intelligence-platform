import type { TowerRow } from '../live/contracts';
import { formatPlace } from './formatPlace';
import type { PitStay } from './CarTracker';
import type { SectorFlag } from './SectorFlags';

/** How a car crossed the line. */
export interface BookedLap {
  /** The lap that ended. Zero is the start, or the first that was seen of a car on its first lap. */
  readonly lap: number;
  readonly at: number;
  readonly position: number | null;
  /** The car was in the pit lane on it. */
  readonly pit: boolean;
}

/** Something to remember about the race. */
export interface Happening {
  readonly at: number;
  /** The lap of the car, or of the leader when it is about everybody. */
  readonly lap: number | null;
  /** Null when it is about everybody. */
  readonly driverKey: string | null;
  readonly what: string;
  /** So common that it is only of interest for the chosen driver. */
  readonly minor?: boolean;
}

/** What has been seen of the race so far. There is a new object whenever something has been added. */
export interface RaceStory {
  readonly laps: ReadonlyMap<string, readonly BookedLap[]>;
  readonly happenings: readonly Happening[];
}

interface Page {
  completed: number | null;
  finishStatus: number;
  penalties: number;
  pit: boolean;
  laps: BookedLap[];
}

const FINISHED = 1;
const OUT: Readonly<Record<number, string>> = {
  2: 'Out of the race',
  3: 'Did not qualify',
  4: 'Did not start',
  5: 'Disqualified',
};

/** Writes down what happens in the race, for those who look a little later. */
export class RaceBook {
  private readonly pages = new Map<string, Page>();
  private readonly laps = new Map<string, readonly BookedLap[]>();
  private happenings: Happening[] = [];
  private yellow = new Set<number>();
  private current: RaceStory = { laps: this.laps, happenings: this.happenings };

  get story(): RaceStory {
    return this.current;
  }

  /** Takes in one update of the timing. The flags are those of the sectors at that moment. */
  push(at: number, rows: readonly TowerRow[], flags: readonly SectorFlag[]): void {
    const before = this.happenings.length;
    let turned = false;
    for (const row of rows) {
      turned = this.follow(at, row) || turned;
    }
    this.followFlags(at, rows, flags);

    if (turned || this.happenings.length !== before) {
      this.current = { laps: this.laps, happenings: this.happenings };
    }
  }

  /** A car has come out of the pit lane. */
  leftPits(at: number, row: TowerRow, { from, stood, lap }: PitStay): void {
    this.note({
      at,
      lap,
      driverKey: row.driverKey,
      what: `${stood ? 'Stop' : 'Drove through the pits'}, ${Math.round(at - from)} s in the pit lane`,
    });
    this.current = { laps: this.laps, happenings: this.happenings };
  }

  reset(): void {
    this.pages.clear();
    this.laps.clear();
    this.happenings = [];
    this.yellow = new Set();
    this.current = { laps: this.laps, happenings: this.happenings };
  }

  private note(happening: Happening): void {
    this.happenings = [...this.happenings, happening];
  }

  /** Returns whether there is something new about its laps. */
  private follow(at: number, row: TowerRow): boolean {
    const completed = row.completedLaps ?? null;
    const penalties = row.penaltyCount ?? 0;
    const position = row.position ?? null;
    const page = this.pages.get(row.driverKey);
    if (page === undefined) {
      const laps = completed === 0 ? [{ lap: 0, at, position, pit: false }] : [];
      this.pages.set(row.driverKey, {
        completed,
        finishStatus: row.finishStatus,
        penalties,
        pit: row.inPitLane === true,
        laps,
      });
      this.laps.set(row.driverKey, laps);
      return laps.length > 0;
    }

    const lap = completed === null ? null : completed + 1;
    if (penalties > page.penalties) {
      this.note({ at, lap, driverKey: row.driverKey, what: 'Penalty' });
    }
    page.penalties = penalties;

    if (row.finishStatus !== page.finishStatus) {
      this.finish(at, row, lap);
      page.finishStatus = row.finishStatus;
    }

    page.pit ||= row.inPitLane === true;
    if (completed === null || completed === page.completed) {
      return false;
    }

    // Fewer than before is another start, and what was seen of the old one is not about this one.
    const kept = page.laps.filter((booked) => booked.lap < completed);
    page.laps = [...kept, { lap: completed, at, position, pit: page.pit }];
    page.completed = completed;
    page.pit = row.inPitLane === true;
    this.laps.set(row.driverKey, page.laps);
    return true;
  }

  private finish(at: number, row: TowerRow, lap: number | null): void {
    const { driverKey, finishStatus } = row;
    if (finishStatus === FINISHED) {
      this.note({
        at,
        lap: row.completedLaps ?? null,
        driverKey,
        what: `Finished ${formatPlace(row.position)}`,
        minor: row.position !== 1,
      });
    } else if (OUT[finishStatus] !== undefined) {
      this.note({ at, lap, driverKey, what: OUT[finishStatus] });
    }
  }

  private followFlags(at: number, rows: readonly TowerRow[], flags: readonly SectorFlag[]): void {
    const yellow = new Set(
      flags.filter(({ flag }) => flag === 'yellow').map(({ number }) => number),
    );
    const done = rows[0]?.completedLaps ?? null;
    const lap = done === null ? null : done + 1;

    for (const number of yellow) {
      if (!this.yellow.has(number)) {
        this.note({ at, lap, driverKey: null, what: `Yellow in sector ${number}` });
      }
    }
    // Green is what was seen to clear. A yellow that is only no longer reported has not.
    for (const { number, flag } of flags) {
      if (flag === 'green' && this.yellow.has(number)) {
        this.note({ at, lap, driverKey: null, what: `Sector ${number} is clear` });
      }
    }

    this.yellow = yellow;
  }
}

/** The changes of place of one car, from line to line. */
export function placesOf(driverKey: string, laps: readonly BookedLap[]): readonly Happening[] {
  return laps.flatMap((now, i) => {
    const before = laps[i - 1];
    return before === undefined ||
      before.lap !== now.lap - 1 ||
      before.position === null ||
      now.position === null ||
      before.position === now.position
      ? []
      : [
          {
            at: now.at,
            lap: now.lap,
            driverKey,
            what: `${formatPlace(before.position)} to ${formatPlace(now.position)}`,
          },
        ];
  });
}
