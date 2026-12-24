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
import { LapLoader } from './LapLoader';
import type { StoredSessionData } from './storedSession';
import { createTrack, type Track } from './track';
import { useLapTraces, useLoader } from './useLapTraces';
import { useReferenceSession } from './useOtherSessions';

const NO_LAPS: readonly number[] = [];

const lapWithNumber = (laps: readonly LapEntry[], number: number | undefined): LapEntry | null =>
  laps.find((lap) => lap.recorded && lap.number === number) ?? null;

export type ComparedLaps = ReturnType<typeof useComparedLaps>;

export interface OwnLaps {
  readonly track: Track;
  readonly loader: LapLoader;
}

/**
 * What has been loaded of the session's own laps. For the page to keep, so that they are still there
 * after a visit to a tab that does not show them. Nothing is loaded before somebody wants a lap.
 */
export function useOwnLaps({ session, sampledLapNumbers }: StoredSessionData): OwnLaps {
  const sim = useSim();
  const { recordingId, layoutLengthMeters } = session;

  return useMemo(() => {
    const track = createTrack(layoutLengthMeters);
    return {
      track,
      loader: new LapLoader(recordingId, sampledLapNumbers, sim.laps, track, 'every'),
    };
  }, [recordingId, layoutLengthMeters, sampledLapNumbers, sim]);
}

/**
 * The laps of a session and the two of them that the address is about, with their traces. With
 * `onlyCorners` just the lap that the corners are those of is loaded.
 */
export function useComparedLaps(
  { session, laps, sampledLapNumbers }: StoredSessionData,
  { track, loader }: OwnLaps,
  search: CompareSearch,
  onlyCorners: boolean,
) {
  const sim = useSim();
  const entries = useMemo(() => lapEntries(laps, sampledLapNumbers), [laps, sampledLapNumbers]);
  const lap = lapWithNumber(entries, search.lap) ?? defaultLap(entries);

  const isOther = search.refSession !== undefined && search.refSession !== session.recordingId;
  const answer = useReferenceSession(isOther ? search.refSession : undefined, session.layoutId);
  const other = answer === 'failed' ? null : answer;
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
  const others = useLapTraces({
    recordingId: other?.id ?? null,
    recorded: other?.recorded ?? NO_LAPS,
    sim: sim.laps,
    track,
    extent: 'wanted',
    lap: onlyCorners ? undefined : reference?.number,
  });

  return {
    track,
    entries,
    lap,
    isOther,
    /** The other session could not be loaded. */
    otherFailed: answer === 'failed',
    other,
    referenceLaps,
    reference,
    /** Every lap of this session. */
    own,
    /** Where the reference is. */
    source: isOther ? others : own,
    retry: () => {
      own.retry();
      others.retry();
    },
  };
}
