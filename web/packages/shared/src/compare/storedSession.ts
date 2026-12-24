import { fetchLaps, fetchSampledLapNumbers, fetchRecording } from '../history/client';
import type { StoredLap, StoredRecording } from '../history/contracts';

/** What has to be known about a session before any of its laps can be chosen. */
export interface StoredSessionData {
  readonly session: StoredRecording;
  readonly laps: readonly StoredLap[];
  /** Which laps have telemetry. Not the same list as `laps`. */
  readonly sampledLapNumbers: readonly number[];
}

export async function loadStoredSession(
  recordingId: string,
  signal?: AbortSignal,
): Promise<StoredSessionData> {
  const [session, laps, sampledLapNumbers] = await Promise.all([
    fetchRecording(recordingId, signal),
    fetchLaps(recordingId, signal),
    fetchSampledLapNumbers(recordingId, signal),
  ]);

  return { session, laps, sampledLapNumbers };
}
