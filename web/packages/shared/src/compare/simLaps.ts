import type { StoredLapSamples } from '../history/contracts';
import type { Pane } from '../layout/pane';
import type { LapSamples } from '../lap/lapCurve';

/** One lap's samples as the read service sends them: a list per channel. */
export type LapColumns = Readonly<
  Record<string, readonly (number | boolean | string | null)[] | undefined>
>;

/** What a simulator makes of its own channels. Series are as long as `time`, with NaN for no value. */
export interface LapReading extends LapSamples {
  /**
   * What was recorded, where the reading is something else: `time` when it is not when the sample was
   * taken, and series that were changed to be easier to read.
   */
  readonly recorded?: Readonly<Record<string, ArrayLike<number>>>;
  /** Values that change gradually, by the name a row or a measure uses. */
  readonly lines: Readonly<Record<string, ArrayLike<number>>>;
  /** Values that jump, such as a gear. */
  readonly steps: Readonly<Record<string, ArrayLike<number>>>;
  /** The series that were worked out from others, and not reported by the simulator. */
  readonly calculated?: readonly string[];
}

/** Which channels to ask the read service for, and what to make of them. */
export interface TraceReader {
  readonly channels: readonly string[];
  /** May read a series only when it is asked for, so the columns must not change after this. */
  readonly read: (columns: LapColumns, sampleCount: number) => LapReading;
}

/** When one lap was where, at evenly spaced places, so that every lap can be read at the same one. */
export interface LapTiming {
  /** Seconds since the start line. */
  readonly elapsed: Float64Array;
  /** Whether the start line crossing is known, so that `elapsed` counts from there. */
  readonly started: boolean;
  /** Whether both line crossings are known, so that the whole lap can be compared. */
  readonly complete: boolean;
}

/** The same with everything else that is known at those places. */
export interface LapTrace extends LapTiming {
  /** How many samples of the lap there were. There are more later when it is still being driven. */
  readonly sampleCount: number;
  readonly values: Readonly<Record<string, Float32Array>>;
  /** The names of the values that were worked out from others. */
  readonly calculated: readonly string[];
}

export interface TraceRow {
  /** The series in {@link LapTrace.values}. */
  readonly key: string;
  readonly name: string;
  readonly unit: string;
  readonly height: number;
  /** How high it is on the Race screen. Without one it is not shown there. */
  readonly raceHeight?: number;
  /** Of the numbers beside it. None when left out. */
  readonly decimals?: number;
  /** What this row is together with others, such as one for each wheel. They share a scale. */
  readonly group?: string;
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

/** Rows to look at together, under the time lost. */
export interface TraceSet {
  /** For the address. */
  readonly id: string;
  readonly name: string;
  readonly rows: readonly TraceRow[];
  /** Reads the rows that a lap does not have from the start. Null when it has them all. */
  readonly reader: TraceReader | null;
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

/** Something of which to see how often each value comes. */
export interface Distribution {
  /** Layouts are saved with it, so it never changes. */
  readonly id: string;
  readonly name: string;
  /** One, or one for each wheel. They are drawn to the same scale. */
  readonly rows: readonly TraceRow[];
  readonly reader: TraceReader;
  /** With these, the share on each side of them is written instead of the middle value. */
  readonly limits?: readonly number[];
  /** What the shares are, for the guide. */
  readonly about?: string;
}

/** One value against another, sample by sample. */
export interface Relation {
  /** Layouts are saved with it, so it never changes. */
  readonly id: string;
  readonly name: string;
  /** The names and scales of the axes. */
  readonly x: RelationAxis;
  readonly y: RelationAxis;
  /** One, or one for each wheel or end of the car. They are drawn to the same scale. */
  readonly plots: readonly {
    readonly name: string;
    /** Series from the reader. */
    readonly x: string;
    readonly y: string;
  }[];
  readonly reader: TraceReader;
  /** Only the samples where this series is above a value, such as while a pedal is pressed. */
  readonly when?: { readonly series: string; readonly above: number };
  /**
   * What the line of each lap is: the middle value along the way, or how far it reaches from zero in
   * every direction. For the latter both axes have the same scale. With `none` only the dots of the lap are
   * drawn, for when the values are on several lines at once.
   */
  readonly line: 'middle' | 'reach' | 'none';
  /** For the guide. */
  readonly about: string;
}

/** Says of each sample of a lap whether it is one of some moments. */
export type IsMoment = (at: number) => boolean;

/** Moments of one kind, such as those while a pedal is pressed. */
export interface Condition {
  /** For the address. */
  readonly id: string;
  readonly name: string;
  readonly reader: TraceReader;
  readonly is: (reading: LapReading) => IsMoment;
  /** For the guide. */
  readonly about: string;
}

export type RelationAxis = Pick<TraceRow, 'name' | 'unit' | 'range'>;

/** A circuit seen from above, at every place of the track: metres to the right and up. NaN where unknown. */
export interface Outline {
  readonly x: Float32Array;
  readonly y: Float32Array;
}

export interface MappedLap {
  readonly recordingId: string;
  readonly lapNumber: number;
}

/** What the track map can show besides the time lost. */
export interface MapColour {
  /** For the address. */
  readonly id: string;
  readonly name: string;
  /**
   * From {@link SimLaps.rows}. One with `fill` is as strong as its value and not there at zero. One with
   * `step` also has its values written beside the track.
   */
  readonly rows: readonly string[];
}

/** How to find out where a circuit goes. */
export interface CircuitMap {
  /** A lap to draw the circuit of a session from. Null when there is none. */
  readonly find: (recordingId: string, signal: AbortSignal) => Promise<MappedLap | null>;
  /** Reads what {@link outline} needs. */
  readonly reader: TraceReader;
  readonly outline: (lap: LapTrace) => Outline;
  readonly colours: readonly MapColour[];
}

/** What an app tells the shared code about the laps of its simulator. */
export interface SimLaps extends TraceReader {
  /** Those of the channels that `time` and `fraction` are read from. They are enough for a {@link LapTiming}. */
  readonly timing: readonly string[];
  /** The rows that every lap has, stored or live. */
  readonly rows: readonly TraceRow[];
  /** What to show of the laps that are compared. The first is shown until another is chosen. */
  readonly sets: readonly TraceSet[];
  /** The same rows, one kind at a time. */
  readonly singles: readonly TraceSet[];
  /** The rows that are worth following second by second, by their keys, and what they are together. */
  readonly recent: { readonly name: string; readonly rows: readonly string[] };
  readonly distributions: {
    readonly charts: readonly Distribution[];
    /** The ready-made tab with some of them. */
    readonly pane: Pane;
  };
  readonly relations: {
    readonly charts: readonly Relation[];
    readonly pane: Pane;
  };
  /** What histograms and scatter charts can be limited to. */
  readonly conditions: readonly Condition[];
  /** Left out by a simulator that does not say where the car is. */
  readonly map?: CircuitMap;
  readonly measures: readonly LapMeasure[];
  /** Where the second sector starts, then the third, as positions in the trace. */
  readonly sectors: (lap: LapTrace) => readonly number[];
  /** Places that separate one corner from the next, which no marked loss may cross. */
  readonly corners: (lap: LapTrace, metresPerStep: number) => readonly number[];
}
