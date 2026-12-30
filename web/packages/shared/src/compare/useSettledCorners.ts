import { useMemo } from 'react';
import { useSim } from '../sim/sim';
import { cornerCandidates, cornerParts, type CornerPart } from './cornerTimes';
import { firstWithTrace } from './LapLoader';
import type { LapTrace } from './simLaps';
import type { ComparedLaps } from './useComparedLaps';

/** The lap that the corners are those of. Null when no lap is valid, and undefined until it is there. */
export function cornerLap({ entries, own }: ComparedLaps): LapTrace | null | undefined {
  const fastest = firstWithTrace(cornerCandidates(entries), own);

  return fastest === undefined ? null : (own.traces.get(fastest) ?? undefined);
}

/**
 * The parts of the lap from corner to corner. Null until the fastest lap is there, because with a slower
 * one the corners would move when it arrives. None when no lap is valid.
 */
export function useSettledCorners(compared: ComparedLaps): readonly CornerPart[] | null {
  const { laps } = useSim();
  const { track } = compared;
  const lap = cornerLap(compared);

  return useMemo(
    () => (lap === undefined ? null : lap === null ? [] : cornerParts(laps, track, lap)),
    [lap, laps, track],
  );
}
