import type { StoredLapSamples } from '../history/contracts';
import type { LapSamples } from '../lap/lapCurve';

/** One lap's samples as the read service sends them: a list per channel. */
export type LapColumns = Readonly<
  Record<string, readonly (number | boolean | string | null)[] | undefined>
>;

/** What a simulator makes of its own channels. Series are as long as `time`, with NaN for no value. */
export interface LapReading extends LapSamples {
  /** Values that change gradually, by the name a row or a measure uses. */
  readonly lines: Readonly<Record<string, ArrayLike<number>>>;
  /** Values that jump, such as a gear. */
  readonly steps: Readonly<Record<string, ArrayLike<number>>>;
}

/** One lap at evenly spaced places, so that every lap can be read at the same one. */
export interface LapTrace {
  /** Seconds since the start line. */
  readonly elapsed: Float64Array;
  /** Whether the start line crossing is known, so that `elapsed` counts from there. */
  readonly started: boolean;
  /** Whether both line crossings are known, so that the whole lap can be compared. */
  readonly complete: boolean;
  readonly values: Readonly<Record<string, Float32Array>>;
}

export interface TraceRow {
  /** The series in {@link LapTrace.values}. */
  readonly key: string;
  readonly name: string;
  readonly unit: string;
  readonly height: number;
  /** How high it is on the Race screen. Without one it is not shown there. */
  readonly raceHeight?: number;
  /** Only a chart of its own, and not in the stack where laps are compared. */
  readonly alone?: boolean;
  /** The colour's name in the stylesheet. */
  readonly colour: string;
  /** Fixed ends of the scale, or as far to each side of zero. Otherwise it fits the laps on screen. */
  readonly range?: readonly [number, number] | 'centred';
  readonly fill?: boolean;
  readonly step?: boolean;
  /** A series that is above zero while a driver aid works, drawn as a bar over the row. */
  readonly aid?: string;
  /** For the guide. The screen itself has no explanations. */
  readonly about: string;
}

/** One number about a part of the lap. */
export interface LapMeasure {
  readonly name: string;
  readonly unit: string;
  readonly decimals: number;
  /** The number is a place on the lap, as a position in the trace. */
  readonly place?: boolean;
  readonly of: (lap: LapTrace, from: number, to: number) => number | null;
  /** For the guide. */
  readonly about: string;
}

/** One lap recorded from the live data, with enough of its neighbours to see the car cross the line. */
export interface RecordedLap {
  readonly lap: StoredLapSamples;
  readonly before: StoredLapSamples | undefined;
  readonly after: StoredLapSamples | undefined;
}

/** The last seconds, whatever lap they were on. All lists are equally long. */
export interface RecentSamples {
  /** When each was taken, in seconds. */
  readonly time: readonly number[];
  readonly lapNumber: readonly number[];
  readonly channels: LapColumns;
}

/** What has been recorded of a car that is being followed. */
export interface RecordedLaps {
  /** Changes with every sample. */
  readonly version: number;
  /** The lap in progress. It grows, so read it now and do not keep it. */
  readonly running: RecordedLap | null;
  readonly best: { readonly recorded: RecordedLap; readonly timeMs: number } | null;
  /** The two laps before the one in progress, newest first, whether they count or not. */
  readonly completed: readonly RecordedLap[];
  readonly recent: RecentSamples;
}

/** What an app tells the shared code about the laps of its simulator. */
export interface SimLaps {
  /** What to ask the read service for. */
  readonly channels: readonly string[];
  readonly read: (columns: LapColumns, sampleCount: number) => LapReading;
  readonly rows: readonly TraceRow[];
  /** The rows that are worth following second by second, by their keys, and what they are together. */
  readonly recent: { readonly name: string; readonly rows: readonly string[] };
  readonly measures: readonly LapMeasure[];
  /** Where the second sector starts, then the third, as positions in the trace. */
  readonly sectors: (lap: LapTrace) => readonly number[];
  /** Places that separate one corner from the next, which no marked loss may cross. */
  readonly corners: (lap: LapTrace, metresPerStep: number) => readonly number[];
}
