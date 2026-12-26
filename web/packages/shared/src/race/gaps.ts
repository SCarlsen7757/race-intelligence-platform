import type { PlaceLog } from './CarTracker';

/** Further apart than this in the log, and what happened in between is unknown. */
const HOLE_SECONDS = 5;

/** The value of `to` where `from` reaches `target`, on a straight line between two entries. */
function read(
  from: readonly number[],
  to: readonly number[],
  at: readonly number[],
  target: number,
) {
  let low = 0;
  let high = from.length - 1;
  if (high < 0 || target < from[0]! || target > from[high]!) {
    return Number.NaN;
  }

  while (low < high) {
    const middle = (low + high) >> 1;
    if (from[middle]! < target) {
      low = middle + 1;
    } else {
      high = middle;
    }
  }

  if (from[low] === target) {
    return to[low]!;
  }

  return at[low]! - at[low - 1]! > HOLE_SECONDS
    ? Number.NaN
    : to[low - 1]! +
        ((target - from[low - 1]!) / (from[low]! - from[low - 1]!)) * (to[low]! - to[low - 1]!);
}

const timeAt = (log: PlaceLog, progress: number) => read(log.progress, log.at, log.at, progress);
const progressAt = (log: PlaceLog, at: number) => read(log.at, log.progress, log.at, at);

/**
 * Seconds between two cars at one moment: how long ago the one in front was where the other is now.
 * Above zero is behind the driver. NaN when either was not seen.
 */
export function gapAt(driver: PlaceLog, other: PlaceLog, at: number): number {
  const mine = progressAt(driver, at);
  const theirs = progressAt(other, at);

  return theirs >= mine ? timeAt(other, mine) - at : at - timeAt(driver, theirs);
}

export interface GapPoint {
  /** Laps the driver had done, with the part of the lap. */
  readonly lap: number;
  readonly seconds: number;
}

/** The gap from one of the driver's laps until now. */
export function gapHistory(
  driver: PlaceLog,
  other: PlaceLog,
  fromLap: number,
  everySeconds: number,
): readonly GapPoint[] {
  const points: GapPoint[] = [];
  let last = -Infinity;
  driver.progress.forEach((lap, i) => {
    const at = driver.at[i]!;
    if (lap >= fromLap && at - last >= everySeconds) {
      points.push({ lap, seconds: gapAt(driver, other, at) });
      last = at;
    }
  });

  return points;
}

/** Below zero is ahead of the driver. */
export const gapInWords = (seconds: number): string =>
  `${Math.abs(seconds).toFixed(1)} s ${seconds < 0 ? 'ahead' : 'behind'}`;
