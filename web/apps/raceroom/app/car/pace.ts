import type { StoredLap } from '@race-intelligence/shared/history/contracts.ts';
import type { TrendLine } from '@race-intelligence/shared/race/drawTrend.ts';
import { median } from '@race-intelligence/shared/race/median.ts';
import { ordinaryLaps } from '@race-intelligence/shared/race/ordinaryLaps.ts';
import type { CarSamples } from './CarHistory';
import { stintsOf } from './storedSamples';

/**
 * Percent of the lap time for every 10 litres.
 *
 * It is an assumption. Within a stint the tank gets emptier as the tyres get older, so the laps cannot tell
 * the one from the other.
 */
export const USUAL_FUEL_COST = 0.15;
export const HIGHEST_FUEL_COST = 1;

/** With fewer laps than this, one that is a little slow would decide where the line goes. */
const LEAST_LAPS = 5;

/**
 * How wide the likely range is, in standard deviations. 2 is usual for laps that have nothing to do with each
 * other, but a driver has good and bad phases. With this one, 95 of 100 stints driven by the simulator had its
 * real loss in the range.
 */
const LIKELY = 2.6;

export interface PacedLap {
  readonly lap: number;
  /** What it would have taken with an empty tank. */
  readonly ms: number;
}

export interface PacedStint {
  readonly from: number;
  readonly to: number;
  readonly laps: readonly PacedLap[];
  /** The middle one of those laps. */
  readonly paceMs: number | null;
  /** The line through them. Null when there are too few. */
  readonly line: {
    /** At lap 0, which is only where it is written from. */
    readonly startMs: number;
    /** How much slower every lap is than the one before. */
    readonly perLapMs: number;
    /** Where that most likely is, because laps differ for many other reasons. */
    readonly likelyMs: readonly [least: number, most: number];
    /** Half of the laps are closer to the line than this. */
    readonly variesMs: number;
  } | null;
}

/** Null for what cannot be one. */
export function fuelCostOf(text: string): number | null {
  const cost = text.trim() === '' ? Number.NaN : Number(text);
  return cost >= 0 && cost <= HIGHEST_FUEL_COST ? cost : null;
}

/** The fuel cost in the address, or the usual one when it makes no sense. */
export const readFuelCost = (text: string | undefined): number =>
  fuelCostOf(text ?? '') ?? USUAL_FUEL_COST;

/** What was in the tank in the middle of a lap. */
function fuelOn({ laps, count, channels }: CarSamples, lap: number): number {
  const middle = lap + 0.5;
  const next = laps.findIndex((at, i) => i < count && at >= middle);
  if (laps[next] === middle) {
    return channels.fuelLeft[next]!;
  }

  const before = next - 1;
  if (before < 0 || Math.floor(laps[before]!) !== lap || Math.floor(laps[next]!) !== lap) {
    return Number.NaN;
  }

  const [left, after] = [channels.fuelLeft[before]!, channels.fuelLeft[next]!];
  const share = (middle - laps[before]!) / (laps[next]! - laps[before]!);
  return left + (after - left) * share;
}

/** The middle one of the slopes between every two laps, because a few laps with a mistake do not move it. */
function lineThrough(laps: readonly PacedLap[]): PacedStint['line'] {
  if (laps.length < LEAST_LAPS) {
    return null;
  }

  const slopes = laps
    .flatMap((one, i) =>
      laps.slice(i + 1).map((other) => (other.ms - one.ms) / (other.lap - one.lap)),
    )
    .toSorted((a, b) => a - b);
  // Which of the slopes the range goes to, as in the test of Kendall and Sen.
  const n = laps.length;
  const reach = LIKELY * Math.sqrt((n * (n - 1) * (2 * n + 5)) / 18);
  const least = Math.max(0, Math.round((slopes.length - reach) / 2) - 1);
  const most = Math.min(slopes.length - 1, Math.round((slopes.length + reach) / 2));
  const perLapMs = median(slopes)!;
  const startMs = median(laps.map(({ lap, ms }) => ms - perLapMs * lap))!;

  return {
    startMs,
    perLapMs,
    likelyMs: [slopes[least]!, slopes[most]!],
    variesMs: median(laps.map(({ lap, ms }) => Math.abs(ms - startMs - perLapMs * lap)))!,
  };
}

/**
 * How fast the car was over each stint, as if the tank had been empty all the time.
 *
 * @param inPits Laps into and out of the pits. Those with a new set of tyres or more fuel are found without it.
 */
export function stintPaces(
  samples: CarSamples,
  laps: readonly StoredLap[],
  inPits: readonly number[],
  fuelCost: number,
): readonly PacedStint[] {
  const stints = stintsOf(samples, laps);
  const ordinary = new Set(
    ordinaryLaps(
      stints
        .flatMap((stint) => stint.laps)
        .filter(({ isValid, lapNumber }) => isValid && !inPits.includes(lapNumber))
        .map(({ lapNumber, lapTimeMs }) => ({ lapNumber, value: lapTimeMs!, valid: true })),
    ).map(({ lapNumber }) => lapNumber),
  );

  return stints.map(({ from, to, laps: counted }) => {
    const paced = counted.flatMap(({ lapNumber: lap, lapTimeMs }) => {
      // What costs nothing does not have to be known.
      const share = fuelCost === 0 ? 0 : (fuelCost / 100) * (fuelOn(samples, lap) / 10);
      const ms = lapTimeMs! / (1 + share);
      return ordinary.has(lap) && !Number.isNaN(ms) ? [{ lap, ms }] : [];
    });

    return {
      from,
      to,
      laps: paced,
      paceMs: median(paced.map(({ ms }) => ms)),
      line: lineThrough(paced),
    };
  });
}

/** What is drawn of them. Each lap is in the middle of its place on the axis. */
export function drawnOf(stints: readonly PacedStint[]): { dots: TrendLine; line: TrendLine } {
  const lineOf = (points: readonly PacedLap[]): TrendLine => ({
    laps: points.map(({ lap }) => lap + 0.5),
    values: points.map(({ ms }) => ms),
  });

  return {
    dots: lineOf(stints.flatMap(({ laps }) => laps)),
    line: lineOf(
      stints.flatMap(({ laps, line }) =>
        line === null
          ? []
          : // Without a value there is nothing between one stint and the next.
            [laps[0]!.lap, laps.at(-1)!.lap, Number.NaN].map((lap) => ({
              lap,
              ms: line.startMs + line.perLapMs * lap,
            })),
      ),
    ),
  };
}
