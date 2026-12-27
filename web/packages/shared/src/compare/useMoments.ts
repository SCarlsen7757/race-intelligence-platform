import { useMemo } from 'react';
import type { StoredLapSamples } from '../history/contracts';
import { useSim } from '../sim/sim';
import type { CompareSearch } from './comparison';
import { finderOf, momentsOf, readSelection, type Moments, type Selection } from './moments';
import type { Condition } from './simLaps';
import { oneLap, useLapSamples } from './useLapSamples';

export interface MarkedMoments {
  readonly selection: Selection | null;
  /** The choice of which moments count. Null is all of them. */
  readonly condition: Condition | null;
  /** What was marked, for people. Null when nothing is. */
  readonly name: string | null;
  /** On the lap. Null while it is loading, and when nothing is marked. */
  readonly moments: Moments | null;
  readonly problem: string | null;
  /** Null when it does not help to try again. */
  readonly retry: (() => void) | null;
}

const NONE: readonly string[] = [];

/** The moments in the address, on one lap. Only what is not there already is loaded. */
export function useMoments(
  recordingId: string | null,
  lap: number | undefined,
  search: CompareSearch,
  /** What another part of the screen loads of the same lap. Null until it is there. */
  shared: { readonly channels: readonly string[]; readonly samples: StoredLapSamples | null } = {
    channels: NONE,
    samples: null,
  },
): MarkedMoments {
  const { laps } = useSim();
  const selection = useMemo(() => readSelection(search.moments), [search.moments]);
  const finder = useMemo(() => selection && finderOf(laps, selection), [laps, selection]);
  const condition = laps.conditions.find(({ id }) => id === search.when) ?? null;

  // As text, so that another range in the same chart is not another request.
  const needed =
    finder === null
      ? ''
      : [...new Set([...finder.reader.channels, ...(condition?.reader.channels ?? [])])].join();
  const isShared = needed.split(',').every((channel) => shared.channels.includes(channel));
  const missing = useMemo(
    () => (needed === '' || isShared ? NONE : needed.split(',')),
    [needed, isShared],
  );
  const own = useLapSamples(
    recordingId === null || lap === undefined ? null : oneLap(recordingId, lap),
    missing,
  );
  const samples = isShared ? shared.samples : (own.samples?.[0] ?? null);
  const moments = useMemo(
    () => (finder === null || samples === null ? null : momentsOf(finder, condition, samples)),
    [finder, condition, samples],
  );

  return {
    selection: finder === null ? null : selection,
    condition,
    name:
      finder === null
        ? null
        : condition === null
          ? finder.name
          : `${finder.name}, ${condition.name.toLowerCase()}`,
    moments,
    problem: own.problem,
    retry: own.failed ? own.retry : null,
  };
}
