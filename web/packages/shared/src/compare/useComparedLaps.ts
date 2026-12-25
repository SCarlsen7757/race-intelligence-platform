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
    return { track, loader: loaderOf(data, sim.laps, track, 'every') };
  }, [data, sim]);
}

/**
 * The laps of a driver and the two of them that the address is about, with their traces. With
 * `onlyCorners` just the lap that the corners are those of is loaded.
 */
export function useComparedLaps(
  { session, driver, laps, sampledLapNumbers, recordingOf }: StoredSessionData,
  { track, loader }: OwnLaps,
  search: CompareSearch,
  onlyCorners: boolean,
) {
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
  const own = useLoader(loader, {
    lap: lap?.number,
    reference: isOther ? undefined : reference?.number,
    firstOf: onlyCorners ? candidates : undefined,
  });
  const otherLoader = useMemo(
    () => other && loaderOf(other.data, sim.laps, track, 'wanted'),
    [other, sim, track],
  );
  const others = useLoader(otherLoader, { lap: onlyCorners ? undefined : reference?.number });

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
