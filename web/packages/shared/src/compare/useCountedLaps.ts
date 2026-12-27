import type { StoredTiming } from '../stored/useStoredTiming';
import { useStoredTiming } from '../stored/useStoredTiming';
import { lapsOver, rangeInWords, timingOf, wantedLaps, type Over } from './lapRange';
import type { StoredSessionData } from './storedSession';
import type { ComparedLaps } from './useComparedLaps';
import { oneLap, type WantedLaps } from './useLapSamples';

export interface CountedLaps {
  /** Null while they are not known, and when there are none. */
  readonly lap: WantedLaps | null;
  readonly reference: WantedLaps | null;
  /** Which they are, for people. Null for one lap against another, which the page already says. */
  readonly words: string | null;
  readonly isLoading: boolean;
  readonly problem: string | null;
  /** Null when it does not help to try again. */
  readonly retry: (() => void) | null;
}

const NOTHING: CountedLaps = {
  lap: null,
  reference: null,
  words: null,
  isLoading: false,
  problem: null,
  retry: null,
};
const LOADING: CountedLaps = { ...NOTHING, isLoading: true };

/** What to load for the charts: the two laps in the address, or everything around them. */
export function useCountedLaps(
  data: StoredSessionData,
  { lap, lapFrom, reference, referenceFrom, isOther, other }: ComparedLaps,
  over: Over | null,
  /** Of the session itself. */
  timing: StoredTiming,
): CountedLaps {
  const { sessionId } = data.session;
  const isElsewhere = other !== null && other.data.session.sessionId !== sessionId;
  const elsewhere = useStoredTiming(
    over !== null && isElsewhere ? other.data.session.sessionId : null,
  );

  if (lap === null || lapFrom === null) {
    return NOTHING;
  }
  if (over === null) {
    return {
      ...NOTHING,
      lap: oneLap(lapFrom.recordingId, lap.number),
      reference:
        reference === null || referenceFrom === null
          ? null
          : oneLap(referenceFrom.recordingId, reference.number),
    };
  }

  const lapsOf = (
    whose: StoredSessionData,
    { cars, reload }: StoredTiming,
    number: number,
  ): { readonly laps: readonly number[] } | { readonly instead: CountedLaps } => {
    if (cars === null) {
      return { instead: LOADING };
    }
    if (cars === 'failed') {
      return {
        instead: { ...NOTHING, problem: 'The timing could not be loaded.', retry: reload },
      };
    }

    const laps = lapsOver(over, whose, timingOf(whose, cars), number);
    return laps === null
      ? {
          instead: {
            ...NOTHING,
            problem: 'Nobody knows the stints, because the timing was not stored.',
          },
        }
      : { laps };
  };

  const found = lapsOf(data, timing, lap.number);
  if ('instead' in found) {
    return found.instead;
  }

  const own = found.laps;
  if (own.length === 0) {
    return {
      ...NOTHING,
      problem: 'None of these laps count. Those into and out of the pits do not.',
    };
  }

  const ownWanted = wantedLaps(data, own);
  if (reference === null) {
    return {
      ...NOTHING,
      lap: ownWanted,
      words: rangeInWords(own, null),
      isLoading: isOther && other === null,
    };
  }

  const whose = other?.data ?? data;
  const foundOthers = lapsOf(whose, isElsewhere ? elsewhere : timing, reference.number);
  if ('instead' in foundOthers) {
    return { ...foundOthers.instead, lap: ownWanted, words: rangeInWords(own, null) };
  }

  const others = foundOthers.laps;
  // Also when the address calls their own session another one.
  const isSame =
    whose.session.sessionId === sessionId &&
    whose.entryNumber === data.entryNumber &&
    others[0] === own[0];
  return {
    ...NOTHING,
    lap: ownWanted,
    reference: isSame || others.length === 0 ? null : wantedLaps(whose, others),
    words: rangeInWords(own, isSame ? 'same' : others),
  };
}
