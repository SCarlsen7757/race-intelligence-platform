import type { ReactNode } from 'react';
import type { StoredRecording } from '../history/contracts';
import { sessionTypeName, useSim, type SimDefinition } from '../sim/sim';
import type { CompareChange, LapEntry } from './comparison';
import { LapPicker } from './LapPicker';
import type { ComparedLaps } from './useComparedLaps';
import { useOtherSessions } from './useOtherSessions';

export const nameOf = (entry: LapEntry) => `Lap ${entry.number}`;

/** Another session has laps with the same numbers, so its name goes first. */
export const nameOfReference = (
  sim: SimDefinition,
  { other }: Pick<ComparedLaps, 'other'>,
  entry: LapEntry,
) =>
  other === null
    ? nameOf(entry)
    : `${sessionTypeName(sim, other.session.sessionType)} lap ${entry.number}`;

/** Seconds between the official times of both laps. */
export const officialDifference = ({ lap, reference }: Pick<ComparedLaps, 'lap' | 'reference'>) =>
  lap?.timeMs == null || reference?.timeMs == null ? null : (lap.timeMs - reference.timeMs) / 1000;

/** Chooses the two laps of a stored session, in the address. */
export function ComparedPicker({
  session,
  compared,
  sampled = null,
  onSearch,
  children,
}: {
  session: StoredRecording;
  compared: ComparedLaps;
  /** Seconds by the samples, when they say something else than the official times. */
  sampled?: number | null;
  onSearch: (change: CompareChange) => void;
  /** Beside it. */
  children: ReactNode;
}) {
  const sim = useSim();
  const { entries, lap, isOther, other, referenceLaps, reference } = compared;
  const otherSessions = useOtherSessions(session);

  return (
    <LapPicker
      laps={entries}
      lap={lap}
      onLap={(number) => onSearch({ lap: number })}
      referenceLaps={referenceLaps}
      reference={reference}
      lapName={nameOf}
      referenceLapName={(entry) => nameOfReference(sim, compared, entry)}
      onReference={(number) => onSearch({ ref: number })}
      fromOtherSession={isOther}
      referenceSession={other?.session ?? null}
      otherSessions={otherSessions}
      onReferenceSession={(id) => onSearch({ refSession: id ?? undefined, ref: undefined })}
      total={officialDifference(compared)}
      sampled={sampled}
    >
      {children}
    </LapPicker>
  );
}
