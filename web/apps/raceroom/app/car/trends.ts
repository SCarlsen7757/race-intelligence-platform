import { extent } from '@race-intelligence/shared/compare/scale.ts';
import type { TrendLine } from '@race-intelligence/shared/race/drawTrend.ts';
import type { CarSamples } from './CarHistory';

/** What the scale of a chart has to have room for. */
export interface Scale {
  /** It is never less than this from top to bottom, so that noise does not look like news. */
  readonly least: number;
  /** Values that are always on it. */
  readonly with?: readonly number[];
  /** It never goes outside these. */
  readonly within?: readonly [low: number, high: number];
  readonly label?: (value: number) => string;
}

const ROOM = 0.06;

export function rangeOf(
  lines: readonly TrendLine[],
  { least, with: always = [], within = [-Infinity, Infinity] }: Scale,
  others: readonly (number | null | undefined)[] = [],
): readonly [number, number] {
  const ends = lines.flatMap(
    ({ values, count = values.length }) => extent([values], 0, count - 1) ?? [],
  );
  const all = [...ends, ...always, ...others.filter((value) => value != null)];
  if (all.length === 0) {
    return [0, least];
  }

  const [low, high] = [Math.min(...all), Math.max(...all)];
  const more = Math.max((high - low) * ROOM, (least - (high - low)) / 2);
  const [bottom, top] = [Math.max(within[0], low - more), Math.min(within[1], high + more)];

  // What does not fit on one side of the limits goes on the other.
  return [
    Math.max(within[0], Math.min(bottom, top - least)),
    Math.min(within[1], Math.max(top, bottom + least)),
  ];
}

/** The laps on the axis. There is always at least one. */
export function viewOf(
  { laps, count }: CarSamples,
  finish: number | null = null,
): readonly [from: number, to: number] {
  const from = laps[0]!;
  return [from, Math.max(from + 1, laps[count - 1]!, finish ?? 0)];
}

/** The lap number that the race ends at the start of, for this car. It is a whole one, so it seldom changes. */
export function finishLap({ laps, count }: CarSamples, lapsToGo: number | null): number | null {
  return lapsToGo === null || lapsToGo <= 0 || count === 0
    ? null
    : Math.round(laps[count - 1]! + lapsToGo);
}

/** Where a value goes when it keeps changing like this, up to a limit. */
export function expect(
  { laps, count }: CarSamples,
  value: number,
  perLap: number | null,
  finish: number | null,
  limit: number,
): { readonly lap: number; readonly value: number; readonly reached: boolean } | null {
  const now = laps[count - 1];
  if (
    now === undefined ||
    Number.isNaN(value) ||
    perLap === null ||
    finish === null ||
    finish <= now
  ) {
    return null;
  }

  const last = value + perLap * (finish - now);
  const reached = perLap > 0 ? last >= limit : perLap < 0 && last <= limit;

  return reached
    ? { lap: now + (limit - value) / perLap, value: limit, reached }
    : { lap: finish, value: last, reached };
}
