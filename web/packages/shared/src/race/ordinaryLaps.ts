/** Laps this many times slower than the best are left out. They have a stop or a mistake in them. */
const SLOWEST = 1.06;

interface TimedLap {
  readonly value: number;
  readonly valid: boolean;
}

/** The laps near a driver's own best one, which has to be a lap that counted. */
export function ordinaryLaps<T extends TimedLap>(laps: readonly T[]): readonly T[] {
  const counted = laps.filter(({ valid }) => valid);
  const best = Math.min(...(counted.length > 0 ? counted : laps).map(({ value }) => value));

  return laps.filter(({ value }) => value <= best * SLOWEST && value >= best / SLOWEST);
}
