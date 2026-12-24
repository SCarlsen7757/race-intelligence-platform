import { elapsedAt, lapCurve, lapGrid, type LapSamples } from '../lap/lapCurve';

/**
 * Timing comes ten times a second, which at four times the speed is every 0.4 seconds of the session.
 * This is enough for one that got lost.
 */
const MAX_GAP_SECONDS = 1;

const POINTS = 401;
const GRID = lapGrid(POINTS);

/**
 * How much of a lap's time has gone at each place on it.
 *
 * With this, equal distances on the circle are equal times. By metres, a gap in a slow corner would
 * look smaller than the same gap on a straight.
 */
export interface LapShare {
  /** Seconds that the lap took. */
  readonly seconds: number;
  /** The share of the time, at evenly spaced places. */
  readonly shares: Float64Array;
}

/** Null unless the whole lap was seen, from line to line. */
export function lapShare(samples: LapSamples): LapShare | null {
  const curve = lapCurve(samples, MAX_GAP_SECONDS);
  if (curve?.duration == null) {
    return null;
  }

  const seconds = curve.duration;
  const shares = GRID.map((at) => elapsedAt(curve, at) / seconds);

  return shares.some(Number.isNaN) ? null : { seconds, shares };
}

/** The share of the lap's time at a place. Without a lap to go by, the share of its distance. */
export function shareAt(lap: LapShare | null, fraction: number): number {
  if (lap === null) {
    return fraction;
  }

  const at = Math.min(Math.max(fraction, 0), 1) * (POINTS - 1);
  const before = Math.min(Math.floor(at), POINTS - 2);

  return lap.shares[before]! + (at - before) * (lap.shares[before + 1]! - lap.shares[before]!);
}
