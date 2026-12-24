import { useEffect, useState } from 'react';
import { fetchSessions } from '../history/client';
import type { StoredSession } from '../history/contracts';
import { driversOf, type StoredDriver } from '../history/drivers';
import { least } from '../race/least';
import { lapEntries, type LapEntry } from './comparison';
import { loadRecorder, type StoredSessionData } from './storedSession';

/** The most the read service gives at once. Older sessions than these are not offered. */
const SESSIONS = 200;

/** Somebody whose laps can be the reference. */
export interface OtherDriver {
  /** Of a recording, which finds the session and the driver. */
  readonly id: string;
  readonly session: StoredSession;
  readonly driver: StoredDriver;
  /** The fastest valid lap in a recording with telemetry. */
  readonly bestLapMs: number;
}

/** Everybody in a session who has a lap to compare with, the fastest first. */
export const comparable = (session: StoredSession): readonly OtherDriver[] =>
  driversOf(session)
    .flatMap((driver) => {
      const bestLapMs = least(
        ...driver.recordings
          .filter(({ sampleCount }) => sampleCount > 0)
          .map((recording) => recording.bestLapMs),
      );
      const id = driver.recordings[0]!.recordingId;
      return bestLapMs === null ? [] : [{ id, session, driver, bestLapMs }];
    })
    .sort((a, b) => a.bestLapMs - b.bestLapMs);

/** Everybody in the other sessions on the same layout. Null when they cannot be read. */
export function useOtherSessions({
  sessionId,
  layoutId,
}: StoredSession): readonly OtherDriver[] | null {
  const [others, setOthers] = useState<readonly OtherDriver[] | null>([]);

  useEffect(() => {
    if (layoutId === undefined) {
      return;
    }

    const controller = new AbortController();
    fetchSessions({ layoutId, limit: SESSIONS, signal: controller.signal }).then(
      ({ sessions }) =>
        setOthers(
          sessions.flatMap((session) =>
            session.sessionId === sessionId ? [] : comparable(session),
          ),
        ),
      () => {
        if (!controller.signal.aborted) {
          setOthers(null);
        }
      },
    );

    return () => controller.abort();
  }, [sessionId, layoutId]);

  return others;
}

export interface OtherSession {
  /** What the address says. */
  readonly id: string;
  readonly data: StoredSessionData;
  readonly laps: readonly LapEntry[];
}

/** Whose lap the reference is, and the session it is from. Null while it is loading. */
export function useReferenceSession(
  id: string | undefined,
  { sessionId, layoutId }: StoredSession,
): OtherSession | 'failed' | null {
  const [loaded, setLoaded] = useState<OtherSession | { id: string; failed: true } | null>(null);

  useEffect(() => {
    if (id === undefined) {
      return;
    }

    const controller = new AbortController();
    loadRecorder(id, controller.signal).then(
      (data) =>
        setLoaded(
          // A link can name any session, but only laps of the same layout line up.
          data.session.sessionId === sessionId ||
            (layoutId !== undefined && data.session.layoutId === layoutId)
            ? { id, data, laps: lapEntries(data.laps, data.sampledLapNumbers) }
            : { id, failed: true },
        ),
      () => {
        if (!controller.signal.aborted) {
          setLoaded({ id, failed: true });
        }
      },
    );

    return () => controller.abort();
  }, [id, sessionId, layoutId]);

  if (loaded === null || loaded.id !== id) {
    return null;
  }

  return 'failed' in loaded ? 'failed' : loaded;
}
