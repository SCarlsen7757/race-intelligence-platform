import { useMemo } from 'react';
import { useSim } from '../sim/sim';
import { cornerCandidates, cornerParts, type CornerPart } from './cornerTimes';
import type { ComparedLaps } from './useComparedLaps';

/**
 * The parts of the lap from corner to corner. Null until the fastest lap is there, because with a slower
 * one the corners would move when it arrives. None when no lap is valid.
 */
export function useSettledCorners({
  track,
  entries,
  own: { traces, refused },
}: ComparedLaps): readonly CornerPart[] | null {
  const { laps } = useSim();
  const fastest = cornerCandidates(entries).find(
    (lap) => !refused.has(lap) && traces.get(lap) !== null,
  );
  const isLoading = fastest !== undefined && !traces.has(fastest);

  return useMemo(
    () => (isLoading ? null : (cornerParts(laps, track, entries, traces) ?? [])),
    [isLoading, laps, track, entries, traces],
  );
}
