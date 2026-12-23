import { fetchLaps, fetchSampledLapNumbers, fetchSession } from '../history/client';
import type { StoredLap, StoredSession } from '../history/contracts';

/** What has to be known about a session before any of its laps can be chosen. */
export interface StoredSessionData {
  readonly session: StoredSession;
  readonly laps: readonly StoredLap[];
  /** Which laps have telemetry. Not the same list as `laps`. */
  readonly sampledLapNumbers: readonly number[];
}

export async function loadStoredSession(
  sessionId: string,
  signal?: AbortSignal,
): Promise<StoredSessionData> {
  const [session, laps, sampledLapNumbers] = await Promise.all([
    fetchSession(sessionId, signal),
    fetchLaps(sessionId, signal),
    fetchSampledLapNumbers(sessionId, signal),
  ]);

  return { session, laps, sampledLapNumbers };
}
