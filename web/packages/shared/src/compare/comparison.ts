import type { StoredLap, StoredSession } from '../history/contracts';
import { largestLosses, type Loss } from '../lap/losses';
import type { LapTrace, SimLaps } from './simLaps';
import type { Track } from './track';

/** A part of the lap, as positions in the track's grid. */
export type Part = readonly [from: number, to: number];

/** A lap that was driven. Either half can be missing: samples arrive before a lap is finished. */
export interface LapEntry {
  readonly number: number;
  readonly timeMs: number | null;
  readonly valid: boolean;
  /** Whether there is telemetry to compare. */
  readonly recorded: boolean;
}

/** What the address says is on screen. Whatever it leaves out has a default. */
export interface CompareSearch {
  readonly lap?: number;
  readonly ref?: number;
  /** The recording the reference is from, when it is somebody else's or from another session. */
  readonly refSession?: string;
  /** The marked part, as two lap fractions. */
  readonly part?: string;
  /** The set of traces. */
  readonly traces?: string;
  /** What the track map is coloured by. */
  readonly map?: string;
  /** The values that are marked in a chart. */
  readonly moments?: string;
  /** The kind of moments that count in the charts. */
  readonly when?: string;
  /** Which laps count in the charts, when it is not only the chosen one. */
  readonly over?: string;
}

const LOSSES = 3;
/** Set from real laps: smaller ones could not be told from ordinary variation. */
const MINIMUM_LOSS_SECONDS = 0.05;
const LOSS_RATE = 2;
const LONGEST_LOSS = 0.12;
/** To each side. */
const SMOOTHING_METERS = 20;

/** Further apart than this, the samples and the simulator's own lap time do not describe the same lap. */
const TIME_TOLERANCE_SECONDS = 0.02;

/** What to put in the address. What is undefined is taken out. */
type Change<Search> = { readonly [K in keyof Search]?: Search[K] | undefined };
export type CompareChange = Change<CompareSearch>;

const wholeNumber = (value: unknown): number | undefined =>
  typeof value === 'number' && Number.isSafeInteger(value) ? value : undefined;

const text = (value: unknown): string | undefined =>
  typeof value === 'string' ? value : undefined;

/** Reads the address. Anything that makes no sense is left out, so that the default is shown. */
export const parseCompareSearch = (search: Record<string, unknown>): CompareSearch =>
  withChange<CompareSearch>(
    {},
    {
      lap: wholeNumber(search.lap),
      ref: wholeNumber(search.ref),
      refSession: text(search.refSession),
      part: text(search.part),
      traces: text(search.traces),
      map: text(search.map),
      moments: text(search.moments),
      when: text(search.when),
      over: text(search.over),
    },
  );

export const withChange = <Search extends CompareSearch>(
  search: Search,
  change: Change<Search>,
): Search =>
  Object.fromEntries(
    Object.entries({ ...search, ...change }).filter(([, value]) => value !== undefined),
  ) as object as Search;

export const writePart = (track: Track, part: Part): string =>
  part.map((position) => (position / track.end).toFixed(5)).join('-');

export function readPart(track: Track, text: string | undefined): Part | null {
  const ends = /^([01]\.\d+)-([01]\.\d+)$/.exec(text ?? '');
  if (ends === null) {
    return null;
  }

  const [from, to] = [ends[1], ends[2]].map((end) => Math.round(Number(end) * track.end));

  return from! < to! && to! <= track.end ? [from!, to!] : null;
}

/** Every lap that is known of a driver, in order. */
export function lapEntries(
  laps: readonly StoredLap[],
  recorded: readonly number[],
): readonly LapEntry[] {
  const rows = new Map(laps.map((lap) => [lap.lapNumber, lap]));
  const samples = new Set(recorded);

  return [...new Set([...rows.keys(), ...samples])]
    .sort((a, b) => a - b)
    .map((number) => ({
      number,
      timeMs: rows.get(number)?.lapTimeMs ?? null,
      valid: rows.get(number)?.isValid ?? false,
      recorded: samples.has(number),
    }));
}

/** Valid laps with a time, fastest first. */
export const rankedLaps = (laps: readonly LapEntry[]): readonly LapEntry[] =>
  laps.filter((lap) => lap.valid && lap.timeMs !== null).sort((a, b) => a.timeMs! - b.timeMs!);

export const fastestLap = (laps: readonly LapEntry[]): LapEntry | null =>
  rankedLaps(laps)[0] ?? null;

/**
 * The lap to open on: the latest valid one. A session without any still has to open on something.
 */
export function defaultLap(laps: readonly LapEntry[]): LapEntry | null {
  const recorded = laps.filter((lap) => lap.recorded);

  return (
    recorded.findLast((lap) => lap.valid && lap.timeMs !== null) ??
    recorded.findLast((lap) => lap.timeMs !== null) ??
    recorded.at(-1) ??
    null
  );
}

/** What to compare with: the fastest valid lap that is not the lap itself. */
export const defaultReference = (
  laps: readonly LapEntry[],
  lap: LapEntry | null,
): LapEntry | null =>
  rankedLaps(laps.filter((other) => other.recorded && other.number !== lap?.number))[0] ?? null;

/** The places where the most time was lost, largest first. */
export const findLosses = (
  sim: SimLaps,
  track: Track,
  delta: Float64Array,
  reference: LapTrace,
): readonly Loss[] =>
  largestLosses(delta, {
    breaks: sim.corners(reference, track.metresPerStep),
    count: LOSSES,
    minimumSeconds: MINIMUM_LOSS_SECONDS,
    rate: LOSS_RATE,
    longest: LONGEST_LOSS,
    smoothing: 2 * Math.round(SMOOTHING_METERS / track.metresPerStep) + 1,
  });

/**
 * The difference at the finish by the samples, when it is not the one between the official lap times.
 * Null while they agree.
 */
export function disagreement(official: number | null, delta: Float64Array): number | null {
  const sampled = delta[delta.length - 1]!;

  return official === null ||
    Number.isNaN(sampled) ||
    Math.abs(sampled - official) <= TIME_TOLERANCE_SECONDS
    ? null
    : sampled;
}

/** Room around a marked part, so that it can be seen what led to it. */
export function around(track: Track, [from, to]: Part): Part {
  const room = Math.round((to - from) * 0.6 + 40 / track.metresPerStep);

  return [Math.max(0, from - room), Math.min(track.end, to + room)];
}

const DAY = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'short' });
const TIME = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });

export function sessionLabel(type: string, session: StoredSession): string {
  const start = new Date(session.startedAtUtc);

  return `${type} ${DAY.format(start)} ${TIME.format(start)}`;
}
