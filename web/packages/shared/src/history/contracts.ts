/**
 * The read API's wire shapes, mirrored by hand.
 *
 * The same arrangement as `shared/live/contracts.ts`, and the same conventions: durations end in
 * `Ms`, and a field the server omits is optional here rather than nullable-and-present.
 *
 * The C# records live under Features/ and Shared/ in RaceIntelligence.Read.Api.
 */

/**
 * One stored session and who recorded it.
 *
 * `sessionType` is the **simulator's own raw code**, untranslated — exactly as it arrives over the
 * live socket, and for the same reason.
 */
export interface StoredSession {
  readonly sessionId: string;
  /** When the first recording of it began. */
  readonly startedAtUtc: string;
  readonly trackName?: string;
  readonly layoutName?: string;
  /** The same for every session on one layout, whose laps can be compared. */
  readonly layoutId?: string;
  readonly layoutLengthMeters?: number;
  readonly sessionType: number;
  /** In the order they began. There is always at least one. */
  readonly recordings: readonly StoredRecording[];
}

/** What one driver recorded of a session. */
export interface StoredRecording {
  readonly recordingId: string;
  /** The driver's car in the timing of the session. */
  readonly entryNumber: number;
  readonly startedAtUtc: string;
  readonly endedAtUtc?: string;
  /** The same in every session, whatever the driver is called. */
  readonly driverId: string;
  /** The simulator's id of the driver, such as that of a RaceRoom account. */
  readonly simDriverId: string;
  /** The driver's newest name. */
  readonly driverName: string;
  readonly carName?: string;
  /** What this simulator reports about a session that others may not. Only its own code reads it. */
  readonly details?: unknown;
  /** Driven with a simulator account that is known not to belong to whoever uploaded it. */
  readonly driverMismatch: boolean;
  readonly lapCount: number;
  /** The fastest valid lap. Absent when no valid lap has a time. */
  readonly bestLapMs?: number;
  /** Whether there is anything to chart, however many laps were recorded. */
  readonly hasTelemetry: boolean;
}

/** A page of sessions, newest first. */
export interface StoredSessionPage {
  readonly sessions: readonly StoredSession[];
  /** Send both cursor fields as before and beforeId. Both are absent on the last page. */
  readonly nextBefore?: string;
  readonly nextBeforeId?: string;
}

/** One lap's summary. */
export interface StoredLap {
  readonly lapNumber: number;
  readonly lapTimeMs?: number;
  readonly isValid: boolean;
  /** As {@link StoredRecording.details}, for a lap. */
  readonly details?: unknown;
}

/** How the session went for one driver. Not every session has this, and then only the own car's laps are known. */
export interface CarTiming {
  /** Only means something within the session. */
  readonly entryNumber: number;
  /** What its driver recorded. Empty for somebody without telemetry, and more than one when they came back. */
  readonly recordingIds: readonly string[];
  /** The same in every session. */
  readonly driverId: string;
  /** The driver's newest name. */
  readonly displayName: string;
  /** Whether the game drove it, and not a player. */
  readonly isComputer: boolean;
  readonly carNumber?: number;
  readonly simCarId?: string;
  readonly simCarClassId?: string;
  readonly simLiveryId?: string;
  /** The last that was reported. */
  readonly position?: number;
  readonly positionInClass?: number;
  /** Absent when the car was not seen before the end of its first lap. */
  readonly gridPosition?: number;
  /** Also those from before the recording began, which are not in `laps`. */
  readonly completedLaps?: number;
  /** `DriverFinishStatus`, as on a row of the live timing. */
  readonly finishStatus: number;
  /** Those that were completed while the session was recorded, in order. */
  readonly laps: readonly LapTiming[];
  readonly pitVisits: readonly PitVisit[];
}

/** One completed lap of any car. What was not seen of it is absent. */
export interface LapTiming {
  readonly lapNumber: number;
  /** When it ended, in seconds since the timing began. */
  readonly crossedAt?: number;
  /** At the end of it. */
  readonly position?: number;
  readonly lapTimeMs?: number;
  /** Cumulative, so the last is the whole lap. */
  readonly sectorMs: readonly (number | null)[];
  readonly isValid?: boolean;
}

/** One time through the pit lane. */
export interface PitVisit {
  readonly inLap: number;
  readonly outLap: number;
  /** From one end of the pit lane to the other. */
  readonly seconds: number;
  /** Whether it stood still. */
  readonly stopped: boolean;
}

/**
 * The samples recorded for one lap, in capture order.
 *
 * `channels` holds what the request named, one list each: which channels exist is up to the simulator.
 * One it never reported on this lap is absent, and a single missing value is null.
 */
export interface StoredLapSamples {
  readonly lapNumber: number;
  /** The length of every list. */
  readonly sampleCount: number;
  readonly channels: Readonly<Record<string, readonly (number | boolean | string | null)[]>>;
}

/** One entry per distinct requested lap, sorted by lap number. */
export interface StoredTelemetry {
  readonly recordingId: string;
  readonly laps: readonly StoredLapSamples[];
}

/** A whole session in steps, in the order they were recorded. */
export interface StoredTrend {
  /** The lap of each step. */
  readonly lapNumbers: readonly number[];
  /** One value for each step, or null. A channel that was never reported is absent. */
  readonly channels: Readonly<Record<string, readonly (number | boolean | string | null)[]>>;
}
