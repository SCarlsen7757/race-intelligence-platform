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

/** Everybody else on the same layout who has a lap to compare with. Null when they cannot be read. */
export function useOtherSessions({
  session: { sessionId, layoutId },
  entryNumber,
}: StoredSessionData): readonly OtherDriver[] | null {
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
            driversOf(session)
              .filter(
                (driver) => session.sessionId !== sessionId || driver.entryNumber !== entryNumber,
              )
              .flatMap((driver) => {
                const bestLapMs = least(
                  ...driver.recordings
                    .filter(({ sampleCount }) => sampleCount > 0)
                    .map((recording) => recording.bestLapMs),
                );
                const id = driver.recordings[0]!.recordingId;
                return bestLapMs === null ? [] : [{ id, session, driver, bestLapMs }];
              }),
          ),
        ),
      () => {
        if (!controller.signal.aborted) {
          setOthers(null);
        }
      },
    );

    return () => controller.abort();
  }, [sessionId, layoutId, entryNumber]);

  return others;
}

export interface OtherSession {
  /** What the address says. */
  readonly id: string;
  readonly data: StoredSessionData;
  readonly laps: readonly LapEntry[];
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
    loadRecorder(id, controller.signal).then(
      (data) =>
        setLoaded(
          // A link can name any session, but only laps of the same layout line up.
          layoutId !== undefined && data.session.layoutId === layoutId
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
  }, [id, layoutId]);

  if (loaded === null || loaded.id !== id) {
    return null;
  }

  return 'failed' in loaded ? 'failed' : loaded;
}
