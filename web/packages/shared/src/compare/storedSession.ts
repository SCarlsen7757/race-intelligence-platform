import { fetchLaps, fetchSampledLapNumbers, fetchSession } from '../history/client';
import type { StoredLap, StoredRecording, StoredSession } from '../history/contracts';
import { driversOf, type StoredDriver } from '../history/drivers';

/** One recording of the driver, with the laps it has telemetry of. */
export interface RecordedPart {
  readonly recording: StoredRecording;
  readonly sampledLapNumbers: readonly number[];
}

/** A session and one driver in it: what has to be known before any of the laps can be chosen. */
export interface StoredSessionData {
  readonly session: StoredSession;
  /** The driver's car in the timing. */
  readonly entryNumber: number;
  /** Null for somebody who did not send any data. */
  readonly driver: StoredDriver | null;
  readonly laps: readonly StoredLap[];
  /** Which laps have telemetry. Not the same list as `laps`. */
  readonly sampledLapNumbers: readonly number[];
  readonly parts: readonly RecordedPart[];
  /**
   * Where the telemetry of each lap is. The lap on which a driver left and came back is in two
   * recordings, and this is the one that saw its end.
   */
  readonly recordingOf: ReadonlyMap<number, StoredRecording>;
}

/**
 * Whether the last lap can still grow. Then all recordings of the driver are loaded in one way, because what is loaded of
 * one decides when the next is asked for.
 */
export const goesOn = (parts: readonly RecordedPart[]): boolean =>
  parts.some(({ recording }) => recording.endedAtUtc === undefined);

const inOrder = (a: number, b: number) => a - b;

export async function loadDriver(
  session: StoredSession,
  entryNumber: number,
  signal?: AbortSignal,
): Promise<StoredSessionData> {
  const driver = driversOf(session).find((one) => one.entryNumber === entryNumber) ?? null;
  const loaded = await Promise.all(
    (driver?.recordings ?? []).map(async (recording) => {
      const [laps, sampledLapNumbers] = await Promise.all([
        fetchLaps(recording.recordingId, signal),
        fetchSampledLapNumbers(recording.recordingId, signal),
      ]);
      return { recording, laps, sampledLapNumbers };
    }),
  );

  const recordingOf = new Map(
    loaded.flatMap(({ recording, sampledLapNumbers }) =>
      sampledLapNumbers.map((lap) => [lap, recording] as const),
    ),
  );
  for (const { recording, laps, sampledLapNumbers } of loaded) {
    for (const { lapNumber } of laps) {
      if (sampledLapNumbers.includes(lapNumber)) {
        recordingOf.set(lapNumber, recording);
      }
    }
  }

  return {
    session,
    entryNumber,
    driver,
    laps: loaded.flatMap(({ laps }) => laps).sort((a, b) => a.lapNumber - b.lapNumber),
    sampledLapNumbers: [...recordingOf.keys()].sort(inOrder),
    parts: loaded,
    recordingOf,
  };
}

/** A session with the driver of one of its recordings. */
export async function loadRecorder(
  recordingId: string,
  signal?: AbortSignal,
): Promise<StoredSessionData> {
  const session = await fetchSession(recordingId, signal);

  return loadDriver(session, recorderOf(session, recordingId), signal);
}

/** Whose recording it is. The id of a session is also that of its first recording. */
export const recorderOf = ({ recordings }: StoredSession, recordingId: string): number =>
  (
    recordings.find((recording) => recording.recordingId === recordingId.toLowerCase()) ??
    recordings[0]!
  ).entryNumber;
