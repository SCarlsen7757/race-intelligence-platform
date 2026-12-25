import type { ReactNode } from 'react';
import { isSameDriver } from '../history/drivers';
import { sessionTypeName, useSim, type SimDefinition } from '../sim/sim';
import type { CompareChange, LapEntry } from './comparison';
import { LapPicker } from './LapPicker';
import type { StoredSessionData } from './storedSession';
import type { ComparedLaps } from './useComparedLaps';
import { useOtherSessions } from './useOtherSessions';

export const nameOf = (entry: LapEntry) => `Lap ${entry.number}`;

/** Others have laps with the same numbers, so what sets this one apart goes first. */
export function nameOfReference(
  sim: SimDefinition,
  { session, driver }: StoredSessionData,
  { other }: Pick<ComparedLaps, 'other'>,
  entry: LapEntry,
): string {
  if (other === null) {
    return nameOf(entry);
  }

  const { data } = other;
  const isSomebodyElse =
    data.session.sessionId === session.sessionId ||
    data.driver === null ||
    driver === null ||
    !isSameDriver(data.driver, driver);
  const name = isSomebodyElse
    ? (data.driver?.displayName ?? 'Unknown driver')
    : sessionTypeName(sim, data.session.sessionType);

  return `${name} lap ${entry.number}`;
}

/** Seconds between the official times of both laps. */
export const officialDifference = ({ lap, reference }: Pick<ComparedLaps, 'lap' | 'reference'>) =>
  lap?.timeMs == null || reference?.timeMs == null ? null : (lap.timeMs - reference.timeMs) / 1000;

/** Chooses the lap and what it is compared with, in the address. */
export function ComparedPicker({
  data,
  compared,
  sampled = null,
  onSearch,
  children,
}: {
  data: StoredSessionData;
  compared: ComparedLaps;
  /** Seconds by the samples, when they say something else than the official times. */
  sampled?: number | null;
  onSearch: (change: CompareChange) => void;
  /** Beside it. */
  children: ReactNode;
}) {
  const sim = useSim();
  const { entries, lap, isOther, other, referenceLaps, reference } = compared;
  const otherSessions = useOtherSessions(data.session);

  return (
    <LapPicker
      laps={entries}
      lap={lap}
      onLap={(number) => onSearch({ lap: number })}
      referenceLaps={referenceLaps}
      reference={reference}
      lapName={nameOf}
      referenceLapName={(entry) => nameOfReference(sim, data, compared, entry)}
      onReference={(number) => onSearch({ ref: number })}
      data={data}
      fromOther={isOther}
      other={other?.data ?? null}
      otherSessions={otherSessions}
      onOther={(id) => onSearch({ refSession: id ?? undefined, ref: undefined })}
      total={officialDifference(compared)}
      sampled={sampled}
    >
      {children}
    </LapPicker>
  );
}
