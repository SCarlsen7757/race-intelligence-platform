import { useMemo } from 'react';
import { useSim } from '../sim/sim';
import {
  defaultLap,
  defaultReference,
  fastestLap,
  lapEntries,
  type CompareSearch,
  type LapEntry,
} from './comparison';
import { cornerCandidates } from './cornerTimes';
import { loaderOf, type LapSource } from './DriverLoader';
import type { StoredSessionData } from './storedSession';
import { createTrack, type Track } from './track';
import { useLoader } from './useLapTraces';
import { useReferenceSession } from './useOtherSessions';

const lapWithNumber = (laps: readonly LapEntry[], number: number | undefined): LapEntry | null =>
  laps.find((lap) => lap.recorded && lap.number === number) ?? null;

export type ComparedLaps = ReturnType<typeof useComparedLaps>;

export interface OwnLaps {
  readonly track: Track;
  readonly loader: LapSource | null;
}

/**
 * What has been loaded of the driver's own laps. For the page to keep, so that they are still there
 * after a visit to a tab that does not show them. Nothing is loaded before somebody wants a lap.
 */
export function useOwnLaps(data: StoredSessionData): OwnLaps {
  const sim = useSim();

  return useMemo(() => {
    const track = createTrack(data.session.layoutLengthMeters);
    return { track, loader: loaderOf(data, sim.laps, track, 'timed') };
  }, [data, sim]);
}

/**
 * What a tab needs besides the lap that the corners are those of: the traces of the two laps that the address is
 * about and the timing of the others, only the timing, or nothing.
 */
export type NeededLaps = 'traces' | 'timings' | 'corners';

/**
 * Whether to load the traces of the two laps before the rest. While a recording goes on all of every lap is loaded, and
 * they have to be the first of them, or the last lap could be read before it has grown.
 */
const isFirst = ({ parts }: StoredSessionData, needed: NeededLaps): boolean =>
  needed === 'traces' ||
  (needed === 'timings' && parts.some(({ recording }) => recording.endedAtUtc === undefined));

/** The laps of a driver and the two of them that the address is about, as far as they are needed. */
export function useComparedLaps(
  data: StoredSessionData,
  { track, loader }: OwnLaps,
  search: CompareSearch,
  needed: NeededLaps,
) {
  const { session, driver, laps, sampledLapNumbers, recordingOf } = data;
  const sim = useSim();
  const entries = useMemo(() => lapEntries(laps, sampledLapNumbers), [laps, sampledLapNumbers]);
  const lap = lapWithNumber(entries, search.lap) ?? defaultLap(entries);

  const isOther =
    search.refSession !== undefined &&
    driver?.recordings.some(({ recordingId }) => recordingId === search.refSession) !== true;
  const answer = useReferenceSession(isOther ? search.refSession : undefined, session);
  const other = answer.session;
  const referenceLaps = !isOther ? entries : (other?.laps ?? []);
  const chosen = lapWithNumber(referenceLaps, search.ref);
  const reference = isOther
    ? (chosen ?? fastestLap(referenceLaps.filter((entry) => entry.recorded)))
    : chosen !== null && chosen !== lap
      ? chosen
      : defaultReference(entries, lap);

  const candidates = useMemo(() => cornerCandidates(entries), [entries]);
  const isOwnFirst = isFirst(data, needed);
  const own = useLoader(loader, {
    lap: isOwnFirst ? lap?.number : undefined,
    reference: isOther || !isOwnFirst ? undefined : reference?.number,
    firstOf: candidates,
    others: needed === 'corners' ? undefined : sim.laps.timing,
  });
  const otherLoader = useMemo(
    () => other && loaderOf(other.data, sim.laps, track, 'timed'),
    [other, sim, track],
  );
  const others = useLoader(otherLoader, {
    lap: other && isFirst(other.data, needed) ? reference?.number : undefined,
  });

  return {
    track,
    entries,
    lap,
    isOther,
    /** Why there are no laps of the other driver. */
    otherProblem: answer.problem,
    /** Whether it can help to try that again. */
    otherFailed: answer.failed,
    other,
    referenceLaps,
    reference,
    /** Which recording has the lap. */
    lapFrom: (lap && recordingOf.get(lap.number)) ?? null,
    referenceFrom:
      (reference && (isOther ? other?.data.recordingOf : recordingOf)?.get(reference.number)) ??
      null,
    /** Every lap of this driver. */
    own,
    /** Where the reference is. */
    source: isOther ? others : own,
    retry: () => {
      own.retry();
      others.retry();
      answer.retry();
    },
  };
}
