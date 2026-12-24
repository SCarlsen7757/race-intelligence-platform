import { useEffect, useState } from 'react';
import { fetchRecordings } from '../history/client';
import type { StoredRecording } from '../history/contracts';
import { lapEntries, type LapEntry } from './comparison';
import { loadStoredSession } from './storedSession';

/** The most the read service gives at once. Older sessions than these are not offered. */
const SESSIONS = 200;

/** The other sessions on the same layout that have a lap to compare with. Null when they cannot be read. */
export function useOtherSessions(session: StoredRecording): readonly StoredRecording[] | null {
  const { recordingId, layoutId } = session;
  const [sessions, setSessions] = useState<readonly StoredRecording[] | null>([]);

  useEffect(() => {
    if (layoutId === undefined) {
      return;
    }

    const controller = new AbortController();
    fetchRecordings({ layoutId, limit: SESSIONS, signal: controller.signal }).then(
      (page) =>
        setSessions(
          page.recordings.filter(
            (other) =>
              other.recordingId !== recordingId &&
              other.bestLapMs !== undefined &&
              other.sampleCount > 0,
          ),
        ),
      () => {
        if (!controller.signal.aborted) {
          setSessions(null);
        }
      },
    );

    return () => controller.abort();
  }, [recordingId, layoutId]);

  return sessions;
}

export interface OtherSession {
  readonly id: string;
  readonly session: StoredRecording;
  readonly laps: readonly LapEntry[];
  readonly recorded: readonly number[];
}

/** The session the reference is from. Null while it is loading. */
export function useReferenceSession(
  id: string | undefined,
  layoutId: string | undefined,
): OtherSession | 'failed' | null {
  const [loaded, setLoaded] = useState<OtherSession | { id: string; failed: true } | null>(null);

  useEffect(() => {
    if (id === undefined) {
      return;
    }

    const controller = new AbortController();
    loadStoredSession(id, controller.signal).then(
      ({ session, laps, sampledLapNumbers }) =>
        setLoaded(
          // A link can name any session, but only laps of the same layout line up.
          layoutId !== undefined && session.layoutId === layoutId
            ? {
                id,
                session,
                laps: lapEntries(laps, sampledLapNumbers),
                recorded: sampledLapNumbers,
              }
            : { id, failed: true },
        ),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ id, failed: true });
        }
      },
    );

    return () => controller.abort();
  }, [id, layoutId]);

  if (loaded === null || loaded.id !== id) {
    return null;
  }

  return 'failed' in loaded ? 'failed' : loaded;
}
