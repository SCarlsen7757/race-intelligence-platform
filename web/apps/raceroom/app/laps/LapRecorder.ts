import { EDGE_SAMPLES, lapEdges } from '@race-intelligence/shared/compare/lapTrace.ts';
import type {
  RecentSamples,
  RecordedLap,
  RecordedLaps,
} from '@race-intelligence/shared/compare/simLaps.ts';
import type { StoredLapSamples } from '@race-intelligence/shared/history/contracts.ts';
import { lapCurve, MAX_GAP_SECONDS } from '@race-intelligence/shared/lap/lapCurve.ts';
import type { LapRecord } from '@race-intelligence/shared/live/contracts.ts';
import { RECENT_SECONDS } from '@race-intelligence/shared/race/recent.ts';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import type { FocusFrame } from '../telemetry/contracts';
import { STORED_LAPS } from './storedLaps';

type Value = number | boolean | null;

/** The live channels under the names they are stored with, so both kinds of lap are read the same way. */
const CHANNELS = {
  simulationTime: (frame) => frame.simulationTime,
  trackPositionFraction: (frame) => frame.trackPositionFraction,
  sector: (frame) => frame.sector,
  speed: (frame) => frame.speedMetersPerSecond,
  brake: (frame) => frame.brake,
  throttle: (frame) => frame.throttle,
  steering: (frame) => frame.steering,
  gear: (frame) => frame.gear,
  engineRpm: (frame) => frame.engineRpm,
  clutch: (frame) => frame.clutch,
  absActive: (frame) => frame.absActive,
  tractionControlActive: (frame) => frame.tractionControlActive,
} as const satisfies Partial<
  Record<keyof RaceRoomSample, (frame: FocusFrame) => Value | undefined>
>;

/** Ten minutes at 60 a second. A lap with more than this in it was spent standing still. */
const MAX_SAMPLES = 36_000;

/** The last seconds are cut this seldom, because cutting means copying. */
const CUT_AFTER_SECONDS = 2 * RECENT_SECONDS;

interface OpenLap {
  lapNumber: number;
  sampleCount: number;
  readonly channels: Record<string, Value[]>;
}

interface Seconds {
  readonly time: number[];
  readonly lapNumber: number[];
  readonly channels: Record<string, Value[]>;
}

const lists = (): Record<string, Value[]> =>
  Object.fromEntries(Object.keys(CHANNELS).map((name) => [name, []]));

const newSeconds = (): Seconds => ({ time: [], lapNumber: [], channels: lists() });

const open = (lapNumber: number): OpenLap => ({
  lapNumber,
  sampleCount: 0,
  channels: lists(),
});

/** Whether every part of the lap was seen, from line to line. */
function isWhole({ before, lap, after }: RecordedLap): boolean {
  const parts = [before, lap, after].filter((part) => part !== undefined);
  const all = (name: string) => parts.flatMap((part) => part.channels[name] ?? []);
  const time = all('simulationTime');
  const curve = lapCurve(
    STORED_LAPS.read(
      { simulationTime: time, trackPositionFraction: all('trackPositionFraction') },
      time.length,
    ),
  );

  return (
    curve?.duration != null &&
    curve.elapsed.every((at, i) => i === 0 || at - curve.elapsed[i - 1]! <= MAX_GAP_SECONDS)
  );
}

/**
 * Keeps the last seconds, the lap a car is on, the two before it, and the best lap seen.
 *
 * Whether a lap counts is only known a little after it ended, so the last one waits for that. Nothing
 * older is kept, which is the limit on how much memory a driver takes.
 */
export class LapRecorder implements RecordedLaps {
  private current: OpenLap | null = null;
  private before: StoredLapSamples | undefined;
  private waiting: {
    readonly lap: StoredLapSamples;
    readonly before: StoredLapSamples | undefined;
  } | null = null;
  private records: readonly LapRecord[] = [];
  private seconds = newSeconds();
  private finished: readonly RecordedLap[] = [];
  private bestLap: { readonly recorded: RecordedLap; readonly timeMs: number } | null = null;
  private pushed = 0;
  private lastTime = -Infinity;

  get version(): number {
    return this.pushed;
  }

  get best(): { readonly recorded: RecordedLap; readonly timeMs: number } | null {
    return this.bestLap;
  }

  get completed(): readonly RecordedLap[] {
    return this.finished;
  }

  get recent(): RecentSamples {
    return this.lastSeconds();
  }

  get running(): RecordedLap | null {
    return this.current === null
      ? null
      : { lap: this.current, before: this.before, after: undefined };
  }

  push(frame: FocusFrame): void {
    if (frame.simulationTime < this.lastTime) {
      // The clock went back, so this is another run and not the same lap.
      this.stop();
    }

    this.lastTime = frame.simulationTime;

    this.pushed++;
    this.addToSeconds(frame);

    if (this.current !== null && this.current.lapNumber !== frame.lapNumber) {
      // It began before anybody was watching, unless it was seen from the line. That is checked later.
      this.waiting = { lap: this.current, before: this.before };
      this.finished = [{ ...this.waiting, after: undefined }, ...this.finished.slice(0, 1)];
      this.before = lapEdges(this.current).tail;
      this.current = null;
    }

    this.current ??= open(frame.lapNumber);
    if (this.current.sampleCount === MAX_SAMPLES) {
      // The hole this leaves is also what keeps it from becoming the best lap.
      return;
    }

    for (const [name, read] of Object.entries(CHANNELS)) {
      this.current.channels[name]!.push(read(frame) ?? null);
    }

    this.current.sampleCount++;

    if (this.current.sampleCount === EDGE_SAMPLES) {
      this.decide();
    }
  }

  /** The lap times, as the hub knows them. They arrive on their own, before or after the samples. */
  settle(records: readonly LapRecord[]): void {
    this.records = records;
    this.decide();
  }

  /** Nothing comes for a while, so the last seconds are not the last ones any more. The lap can go on. */
  interrupt(): void {
    this.seconds = newSeconds();
    this.pushed++;
  }

  /** The stream ended, so the lap in progress will not be finished. The best stays. */
  stop(): void {
    this.current = null;
    this.records = [];
    this.before = undefined;
    this.waiting = null;
    this.finished = [];
    this.lastTime = -Infinity;
    this.interrupt();
  }

  private addToSeconds(frame: FocusFrame): void {
    const { time, lapNumber, channels } = this.seconds;
    time.push(frame.simulationTime);
    lapNumber.push(frame.lapNumber);
    for (const [name, read] of Object.entries(CHANNELS)) {
      channels[name]!.push(read(frame) ?? null);
    }

    if (frame.simulationTime - time[0]! > CUT_AFTER_SECONDS) {
      this.seconds = this.lastSeconds();
    }
  }

  private lastSeconds(): Seconds {
    const { time, lapNumber, channels } = this.seconds;
    // One more than there is room for, so that the line begins at the edge.
    const first = time.findIndex((at) => at >= (time.at(-1) ?? 0) - RECENT_SECONDS);
    const from = Math.max(0, first - 1);

    return {
      time: time.slice(from),
      lapNumber: lapNumber.slice(from),
      channels: Object.fromEntries(
        Object.entries(channels).map(([name, values]) => [name, values.slice(from)]),
      ),
    };
  }

  private decide(): void {
    const { waiting, current } = this;
    if (waiting === null || current === null || current.sampleCount < EDGE_SAMPLES) {
      return;
    }

    const record = this.records.find(({ lapNumber }) => lapNumber === waiting.lap.lapNumber);
    if (record === undefined) {
      return;
    }

    this.waiting = null;
    const timeMs = record.lapTimeMs;
    // Validity that is not reported is unknown, and not a no.
    if (record.valid === false || timeMs == null || timeMs >= (this.bestLap?.timeMs ?? Infinity)) {
      return;
    }

    const recorded = { ...waiting, after: lapEdges(current).head };
    if (isWhole(recorded)) {
      this.bestLap = { recorded, timeMs };
    }
  }
}
