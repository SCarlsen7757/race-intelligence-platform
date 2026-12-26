import type { SimBase } from '../sim/sim';
import { classKey } from './classes';
import { isOrdinary, paceOf, type PitVisit, type SeenLap } from './CarTracker';
import { median } from './median';

/** The time a car lost by stopping once. */
export interface MeasuredStop {
  readonly classId: string | null;
  readonly seconds: number;
}

/** Fewer ordinary laps than this say too little about the pace. */
const MIN_LAPS = 2;
/** When the others are this much slower than usual, it is a yellow flag and not a normal stop. */
const SLOW_FIELD = 1.05;
const MIN_OTHERS = 3;
/** Longer than this was a repair, or the driver went to the garage. */
const MAX_SECONDS = 120;

/**
 * What a stop cost: the laps in and out, less as many laps at the car's normal pace.
 *
 * Null for a drive-through, a penalty and a stop under a yellow flag, because they say nothing about
 * the next stop.
 *
 * @param others The laps of every other car.
 */
export function stopLoss(
  { laps, before, stopped }: PitVisit,
  others: readonly (readonly SeenLap[])[],
): number | null {
  const pace = paceOf(before);
  if (!stopped || pace === null || before.filter(isOrdinary).length < MIN_LAPS) {
    return null;
  }

  const from = laps[0]!.endedAt - laps[0]!.seconds;
  const to = laps.at(-1)!.endedAt;
  const slower = others.flatMap((seen) => {
    const usual = paceOf(seen.filter((lap) => lap.endedAt <= from));
    return usual === null
      ? []
      : seen
          .filter((lap) => !lap.pit && lap.endedAt > from && lap.endedAt <= to)
          .map((lap) => lap.seconds / usual);
  });
  if (slower.length >= MIN_OTHERS && median(slower)! > SLOW_FIELD) {
    return null;
  }

  const lost = laps.reduce((sum, lap) => sum + lap.seconds, 0) - laps.length * pace;

  return lost > 0 && lost <= MAX_SECONDS ? lost : null;
}

export interface UsualLoss {
  readonly seconds: number;
  /** How many stops it is from. */
  readonly stops: number;
}

/** The usual loss, from cars of the same class if any of them has stopped. */
export function usualLoss(
  stops: readonly MeasuredStop[],
  classId: string | null,
  groupOf: SimBase['carClassGroup'],
): UsualLoss | null {
  const own = classKey(groupOf, classId);
  const same = stops.filter((stop) => classKey(groupOf, stop.classId) === own);
  const used = same.length > 0 ? same : stops;
  const seconds = median(used.map((stop) => stop.seconds));

  return seconds === null ? null : { seconds, stops: used.length };
}
