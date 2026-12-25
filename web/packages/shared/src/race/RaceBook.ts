import { SECTOR_COUNT, toPerSector } from '../format/sectors';
import type { ChartPart } from '../layout/parts';
import type { TowerRow } from '../live/contracts';
import { formatPlace } from './formatPlace';
import { least } from './least';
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
  /** One of {@link HAPPENINGS}, or one of the simulator's own. */
  readonly kind: string;
  readonly what: string;
  /** So common that it is only of interest for the chosen driver. */
  readonly minor?: boolean;
}

/** What can happen that the timing knows of. */
export const HAPPENINGS: readonly ChartPart[] = [
  { id: 'stop', name: 'Stops', about: 'Everybody in the pit lane, and for how long.' },
  { id: 'yellow', name: 'Yellow sectors', about: 'When a sector goes yellow, and when it clears.' },
  { id: 'penalty', name: 'Penalties', about: 'Given to anybody.' },
  { id: 'finish', name: 'Finishes and retirements', about: 'Who is done, and why.' },
  {
    id: 'place',
    name: 'Changes of place',
    about: 'Only of the chosen driver, from line to line.',
  },
].map((kind) => ({ ...kind, fixed: true }));

/** What has been seen of the race so far. There is a new object whenever something has been added. */
export interface RaceStory {
  readonly laps: ReadonlyMap<string, readonly BookedLap[]>;
  readonly happenings: readonly Happening[];
  /** Each driver's best time in each sector, whichever laps they are from. */
  readonly sectors: ReadonlyMap<string, readonly (number | null)[]>;
  /** Of everybody who has been in it, also after they left. */
  readonly names: ReadonlyMap<string, string>;
}

/** A lap counter that has been lower for this many seconds is right. Two collectors are never this far apart. */
const LOWER_SECONDS = 10;

interface Page {
  completed: number | null;
  /** Since when the lap counter has been lower than that. */
  lowerSince: number | null;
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
  private readonly sectors = new Map<string, readonly (number | null)[]>();
  private readonly names = new Map<string, string>();
  private happenings: Happening[] = [];
  private yellow = new Set<number>();
  private current: RaceStory = this.now();

  get story(): RaceStory {
    return this.current;
  }

  /** Takes in one update of the timing. The flags are those of the sectors at that moment. */
  push(at: number, rows: readonly TowerRow[], flags: readonly SectorFlag[]): void {
    const before = this.happenings.length;
    let turned = false;
    for (const row of rows) {
      this.names.set(row.driverKey, row.displayName);
      const faster = this.followSectors(row);
      turned = this.follow(at, row) || faster || turned;
    }
    this.followFlags(at, rows, flags);

    if (turned || this.happenings.length !== before) {
      this.current = this.now();
    }
  }

  /** A car has come out of the pit lane. */
  leftPits(at: number, row: TowerRow, { from, stood, lap }: PitStay): void {
    this.note({
      at,
      lap,
      driverKey: row.driverKey,
      kind: 'stop',
      what: `${stood ? 'Stop' : 'Drove through the pits'}, ${Math.round(at - from)} s in the pit lane`,
    });
    this.current = this.now();
  }

  reset(): void {
    this.pages.clear();
    this.laps.clear();
    this.sectors.clear();
    this.names.clear();
    this.happenings = [];
    this.yellow = new Set();
    this.current = this.now();
  }

  private now(): RaceStory {
    const { laps, happenings, sectors, names } = this;
    return { laps, happenings, sectors, names };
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
        lowerSince: null,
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
      this.note({ at, lap, driverKey: row.driverKey, kind: 'penalty', what: 'Penalty' });
    }
    page.penalties = penalties;

    if (row.finishStatus !== page.finishStatus) {
      this.finish(at, row, lap);
      page.finishStatus = row.finishStatus;
    }

    page.pit ||= row.inPitLane === true;
    if (completed === null || completed === page.completed) {
      page.lowerSince = null;
      return false;
    }

    // The timing can go on from another collector, which is a moment behind. Only when it stays behind
    // is this another start, and then what was seen of the later laps is not about this one.
    if (page.completed !== null && completed < page.completed) {
      page.lowerSince ??= at;
      if (at - page.lowerSince < LOWER_SECONDS) {
        return false;
      }
      page.laps = page.laps.filter(({ lap: booked }) => booked <= completed);
    } else {
      page.laps = [...page.laps, { lap: completed, at, position, pit: page.pit }];
    }
    page.lowerSince = null;
    page.completed = completed;
    page.pit = row.inPitLane === true;
    this.laps.set(row.driverKey, page.laps);
    return true;
  }

  /** Takes in the sectors of the last lap and the best one. Returns whether one of them was faster. */
  private followSectors(row: TowerRow): boolean {
    const before = this.sectors.get(row.driverKey) ?? [];
    const last = row.previousLapValid === false ? [] : toPerSector(row.previousSectorMs);
    const best = toPerSector(row.bestSectorMs);
    const now = best.map((time, i) => least(before[i], time, last[i]));
    if (now.every((time, i) => time === (before[i] ?? null))) {
      return false;
    }

    this.sectors.set(row.driverKey, now);
    return true;
  }

  private finish(at: number, row: TowerRow, lap: number | null): void {
    const { driverKey, finishStatus } = row;
    if (finishStatus === FINISHED) {
      this.note({
        at,
        lap: row.completedLaps ?? null,
        driverKey,
        kind: 'finish',
        what: `Finished ${formatPlace(row.position)}`,
        minor: row.position !== 1,
      });
    } else if (OUT[finishStatus] !== undefined) {
      this.note({ at, lap, driverKey, kind: 'finish', what: OUT[finishStatus] });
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
        this.note({ at, lap, driverKey: null, kind: 'yellow', what: `Yellow in sector ${number}` });
      }
    }
    // Green is what was seen to clear. A yellow that is only no longer reported has not.
    for (const { number, flag } of flags) {
      if (flag === 'green' && this.yellow.has(number)) {
        this.note({ at, lap, driverKey: null, kind: 'yellow', what: `Sector ${number} is clear` });
      }
    }

    this.yellow = yellow;
  }
}

/** The fastest time of anybody in each sector. */
export const fastestSectors = ({ sectors }: RaceStory): readonly (number | null)[] =>
  Array.from({ length: SECTOR_COUNT }, (_, i) =>
    least(...[...sectors.values()].map((times) => times[i])),
  );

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
            kind: 'place',
            what: `${formatPlace(before.position)} to ${formatPlace(now.position)}`,
          },
        ];
  });
}
