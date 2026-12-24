import { rankedLaps, type LapEntry, type Part } from './comparison';
import type { LoadedLaps } from './LapLoader';
import type { LapTrace, SimLaps } from './simLaps';
import type { Track } from './track';

/** 0 is from the line to the first corner. */
export interface CornerPart {
  readonly corner: number;
  readonly part: Part;
}

/** One part of the lap, on every lap. */
export interface CornerRow {
  /** 0 is from the line to the first corner, and null is the whole lap. */
  readonly corner: number | null;
  readonly part: Part;
  /** The fastest of the valid laps here. */
  readonly best: { readonly lap: number; readonly seconds: number } | null;
  /** The lap that is best after that one. */
  readonly second: number | null;
  /** The middle one of what the valid laps lose here. Null when there are too few of them. */
  readonly usual: number | null;
  /** How far apart the middle half of the valid laps are. */
  readonly spread: number | null;
  /** What each lap loses to the best, in the order of the laps. NaN where it has no time. */
  readonly losses: readonly number[];
}

export interface CornerTimes {
  /** Every lap of the session, also those without a time in any corner. */
  readonly laps: readonly LapEntry[];
  readonly rows: readonly CornerRow[];
}

/** With fewer laps the middle one says nothing. */
const LEAST_LAPS = 3;

/** The value that a share of the others are below. They have to be in order. */
function quantile(sorted: readonly number[], share: number): number {
  const at = (sorted.length - 1) * share;
  const below = Math.floor(at);
  const next = sorted[Math.ceil(at)]!;

  return sorted[below]! + (next - sorted[below]!) * (at - below);
}

/** The corners are those of the first of these laps that has a trace. */
export const cornerCandidates = (entries: readonly LapEntry[]): readonly number[] =>
  rankedLaps(entries.filter(({ recorded }) => recorded)).map(({ number }) => number);

/**
 * The corners of the fastest lap, whatever is being compared, so that they keep their numbers. The
 * first part is number 0 when it starts on the line and not at a corner. Null when no lap is valid.
 */
export function cornerParts(
  sim: Pick<SimLaps, 'corners'>,
  track: Track,
  entries: readonly LapEntry[],
  traces: ReadonlyMap<number, LapTrace | null>,
): readonly CornerPart[] | null {
  const fastest = cornerCandidates(entries)
    .map((lap) => traces.get(lap))
    .find((trace) => trace != null);
  if (fastest === undefined) {
    return null;
  }

  const corners = sim.corners(fastest, track.metresPerStep);
  const starts = corners.length === 0 || corners[0] === 0 ? corners : [0, ...corners];
  const first = corners[0] === 0 ? 1 : 0;

  return starts.map((from, i) => ({
    corner: i + first,
    part: [from, starts[i + 1] ?? track.end],
  }));
}

/** The same while laps are still loading. Null until the lap that decides is there, so that no number changes. */
export function settledCorners(
  sim: Pick<SimLaps, 'corners'>,
  track: Track,
  entries: readonly LapEntry[],
  { traces, refused }: Pick<LoadedLaps, 'traces' | 'refused'>,
): readonly CornerPart[] | null {
  const deciding = cornerCandidates(entries).find(
    (lap) => !refused.has(lap) && traces.get(lap) !== null,
  );

  return deciding === undefined || !traces.has(deciding)
    ? null
    : cornerParts(sim, track, entries, traces);
}

/**
 * Every lap in every corner. A corner lasts until the next one starts, so the rows add up to the lap.
 *
 * Null when no lap is valid, because then there is nothing to measure the others by.
 */
export function cornerTimes(
  sim: Pick<SimLaps, 'corners'>,
  track: Track,
  entries: readonly LapEntry[],
  traces: ReadonlyMap<number, LapTrace | null>,
): CornerTimes | null {
  const parts = cornerParts(sim, track, entries, traces);
  if (parts === null) {
    return null;
  }

  const row = (corner: number | null, part: Part): CornerRow => {
    const seconds = entries.map(({ number }) => {
      const elapsed = traces.get(number)?.elapsed;
      return elapsed === undefined ? Number.NaN : elapsed[part[1]]! - elapsed[part[0]]!;
    });
    const valid = entries
      .map(({ number, valid }, i) => ({ lap: number, valid, seconds: seconds[i]! }))
      .filter((lap) => lap.valid && !Number.isNaN(lap.seconds))
      .sort((a, b) => a.seconds - b.seconds);
    const best = valid[0] ?? null;
    const lost = valid.map((lap) => lap.seconds - best!.seconds);
    const enough = valid.length >= LEAST_LAPS;

    return {
      corner,
      part,
      best: best && { lap: best.lap, seconds: best.seconds },
      second: valid[1]?.lap ?? null,
      usual: enough ? quantile(lost, 0.5) : null,
      spread: enough ? quantile(lost, 0.75) - quantile(lost, 0.25) : null,
      losses: seconds.map((time) => (best === null ? Number.NaN : time - best.seconds)),
    };
  };

  return {
    laps: entries,
    rows: [...parts.map(({ corner, part }) => row(corner, part)), row(null, [0, track.end])],
  };
}
