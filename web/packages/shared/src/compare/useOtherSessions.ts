import { useEffect, useState } from 'react';
import { fetchSessions, ReadApiError } from '../history/client';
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
          .filter(({ hasTelemetry }) => hasTelemetry)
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

interface Reference {
  /** Null while it is loading, and when there is a problem. */
  readonly session: OtherSession | null;
  readonly problem: string | null;
  /** Whether it can help to try again. */
  readonly failed: boolean;
}

const LOADING: Reference = { session: null, problem: null, failed: false };

/** Whose lap the reference is, and the session it is from. */
export function useReferenceSession(
  id: string | undefined,
  { sessionId, layoutId }: StoredSession,
): Reference & { readonly retry: () => void } {
  const [answer, setAnswer] = useState<{ of: string; is: Reference } | null>(null);
  const [attempt, setAttempt] = useState(0);

  useEffect(() => {
    if (id === undefined) {
      return;
    }

    const controller = new AbortController();
    const settle = (is: Partial<Reference>) => {
      if (!controller.signal.aborted) {
        setAnswer({ of: id, is: { ...LOADING, ...is } });
      }
    };
    loadRecorder(id, controller.signal).then(
      (data) => {
        // A link can name any session, but only laps of the same layout line up.
        const isAlike =
          data.session.sessionId === sessionId ||
          (layoutId !== undefined && data.session.layoutId === layoutId);
        settle(
          isAlike
            ? { session: { id, data, laps: lapEntries(data.laps, data.sampledLapNumbers) } }
            : { problem: 'The reference is from another layout.' },
        );
      },
      (cause: unknown) =>
        settle({
          problem: 'The session of the reference could not be loaded.',
          failed: !(cause instanceof ReadApiError && cause.isNotFound),
        }),
    );

    return () => controller.abort();
  }, [id, sessionId, layoutId, attempt]);

  const current = answer !== null && answer.of === id ? answer.is : LOADING;

  return {
    ...current,
    retry: () => {
      if (current.failed) {
        setAnswer(null);
        setAttempt(attempt + 1);
      }
    },
  };
}
