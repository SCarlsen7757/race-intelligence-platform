/**
 * The read API's wire shapes, mirrored by hand.
 *
 * The same arrangement as `shared/live/contracts.ts`, and the same conventions: durations end in
 * `Ms`, and a field the server omits is optional here rather than nullable-and-present.
 *
 * The C# records live under Features/ and Shared/ in RaceIntelligence.Read.Api.
 */

/**
 * One stored session, as the picker needs it.
 *
 * `sessionType` is the **simulator's own raw code**, untranslated — exactly as it arrives over the
 * live socket, and for the same reason.
 */
export interface StoredSession {
  readonly sessionId: string;
  readonly startedAtUtc: string;
  readonly endedAtUtc?: string;
  /** The driver's current display name. */
  readonly driverName?: string;
  /** The name reported for this session specifically — what to show if the driver has since renamed. */
  readonly playerName?: string;
  readonly trackName?: string;
  readonly layoutName?: string;
  /** The same for every session on one layout, whose laps can be compared. */
  readonly layoutId?: string;
  readonly layoutLengthMeters?: number;
  readonly carName?: string;
  readonly sessionType: number;
  /** What this simulator reports about a session that others may not. Only its own code reads it. */
  readonly details?: unknown;
  /** Driven with a simulator account that is known not to belong to whoever uploaded it. */
  readonly driverMismatch: boolean;
  readonly lapCount: number;
  /** The fastest valid lap. Absent when no valid lap has a time. */
  readonly bestLapMs?: number;
  /** Zero means there is nothing to chart, however many laps were recorded. */
  readonly sampleCount: number;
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
  /** As {@link StoredSession.details}, for a lap. */
  readonly details?: unknown;
}

/**
 * One telemetry sample.
 *
 * `channels` holds what the request named, and nothing else: which channels exist is up to the
 * simulator. One it did not report is absent.
 */
export interface StoredSample {
  readonly sequenceNumber: number;
  readonly timestampUtc: string;
  readonly channels: Readonly<Record<string, number | boolean | string>>;
}

/** The samples recorded for one lap, in capture order. */
export interface StoredLapSamples {
  readonly lapNumber: number;
  readonly samples: readonly StoredSample[];
}

/** One entry per distinct requested lap, sorted by lap number. */
export interface StoredTelemetry {
  readonly sessionId: string;
  readonly laps: readonly StoredLapSamples[];
}
