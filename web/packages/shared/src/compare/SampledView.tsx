import { createContext, useContext, useMemo, type ReactNode } from 'react';
import type { StoredLapSamples, StoredSession } from '../history/contracts';
import { useSim } from '../sim/sim';
import { ComparedPicker } from './ComparedPicker';
import {
  readPart,
  writePart,
  type CompareChange,
  type CompareSearch,
  type Part,
} from './comparison';
import { cornerCandidates, cornerParts } from './cornerTimes';
import type { TraceReader } from './simLaps';
import { formatPlace, formatStretch, type Track } from './track';
import type { ComparedLaps } from './useComparedLaps';
import { useLapSamples } from './useLapSamples';

interface Shown {
  readonly lap: StoredLapSamples;
  readonly reference: StoredLapSamples | null;
  /** As shares of the lap. Null is all of it. */
  readonly part: Part | null;
}

const ShownContext = createContext<Shown | null>(null);

/**
 * Two laps as they were recorded, or one part of them, for charts that count or compare the samples.
 * The charts are its children.
 */
export function SampledView({
  session,
  compared,
  search,
  shown,
  onSearch,
  children,
}: {
  session: StoredSession;
  compared: ComparedLaps;
  search: CompareSearch;
  /** The charts on screen. Only what they need is loaded. */
  shown: readonly string[];
  onSearch: (change: CompareChange) => void;
  children: ReactNode;
}) {
  const { laps } = useSim();
  const { track, lap, reference, isOther, other } = compared;
  const names = shown.join();
  const channels = useMemo(
    () => [
      ...new Set(
        [...laps.distributions.charts, ...laps.relations.charts]
          .filter(({ id }) => names.split(',').includes(id))
          .flatMap(({ reader }) => reader.channels),
      ),
    ],
    [laps, names],
  );
  const own = useLapSamples(session.sessionId, lap?.number, channels);
  const others = useLapSamples(
    isOther ? (other?.id ?? null) : session.sessionId,
    reference?.number,
    channels,
  );
  const marked = readPart(track, search.part);
  const [from, to] = marked ?? [null, 0];
  const value = useMemo(
    (): Shown | null =>
      own.samples && {
        lap: own.samples,
        reference: others.samples,
        part: from === null ? null : [from / track.end, to / track.end],
      },
    [own.samples, others.samples, from, to, track],
  );

  const corners = useCorners(compared);
  // Other laps that failed are not needed here.
  const cornersFailed = corners === null && compared.own.failed;

  const problem = compared.otherFailed
    ? 'The session of the reference could not be loaded.'
    : (own.problem ??
      others.problem ??
      (cornersFailed ? 'The corners could not be loaded.' : null));
  const isLoading =
    problem === null &&
    (own.samples === null ||
      (isOther && other === null) ||
      (reference !== null && others.samples === null));
  const retry = () => {
    own.retry();
    others.retry();
    if (cornersFailed) {
      compared.retry();
    }
  };

  return (
    <div className="sampled">
      <ComparedPicker session={session} compared={compared} onSearch={onSearch}>
        <PartPicker track={track} corners={corners ?? []} marked={marked} onSearch={onSearch} />
      </ComparedPicker>
      <div className="compare__state" role="status">
        {isLoading && <p>Loading laps…</p>}
        {problem !== null && <p>{problem}</p>}
        {(own.failed || others.failed || cornersFailed) && (
          <button type="button" className="button" onClick={retry}>
            Try again
          </button>
        )}
      </div>
      {value !== null && <ShownContext value={value}>{children}</ShownContext>}
    </div>
  );
}

const WHOLE_LAP = '';

/** The parts of the lap from corner to corner. Null while the lap to take them from is loading. */
function useCorners({ track, entries, own: { traces, refused } }: ComparedLaps) {
  const { laps } = useSim();
  // Not from a slower lap while the fastest is still loading, because the corners would then move.
  const fastest = cornerCandidates(entries).find(
    (lap) => !refused.has(lap) && traces.get(lap) !== null,
  );
  const isLoading = fastest !== undefined && !traces.has(fastest);

  return useMemo(
    () => (isLoading ? null : (cornerParts(laps, track, entries, traces) ?? [])),
    [isLoading, laps, track, entries, traces],
  );
}

/** The whole lap, one corner, or what is marked on the traces. */
function PartPicker({
  track,
  corners,
  marked,
  onSearch,
}: {
  track: Track;
  corners: NonNullable<ReturnType<typeof useCorners>>;
  marked: Part | null;
  onSearch: (change: CompareChange) => void;
}) {
  const options = corners.map(({ corner, part }) => ({
    value: writePart(track, part),
    name: corner === 0 ? 'Line to corner 1' : `Corner ${corner}, ${formatPlace(track, part[0])}`,
  }));
  const value = marked === null ? WHOLE_LAP : writePart(track, marked);

  return (
    <label className="lap-picker__set">
      <span>Part</span>
      <select
        value={value}
        onChange={({ target }) => onSearch({ part: target.value || undefined })}
      >
        <option value={WHOLE_LAP}>Whole lap</option>
        {marked !== null && !options.some((option) => option.value === value) && (
          <option value={value}>{formatStretch(track, marked)}</option>
        )}
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.name}
          </option>
        ))}
      </select>
    </label>
  );
}

/** Both laps as a chart reads them. Keep `reader` the same between renders. */
export function useReadings(reader: TraceReader) {
  const { lap, reference, part } = useContext(ShownContext)!;

  return useMemo(() => {
    const read = ({ channels, sampleCount }: StoredLapSamples) =>
      reader.read(channels, sampleCount);

    return { lap: read(lap), reference: reference && read(reference), part };
  }, [reader, lap, reference, part]);
}

/** Whether some of these were worked out from others. */
export const isCalculated = (
  { lap, reference }: ReturnType<typeof useReadings>,
  keys: readonly string[],
): boolean =>
  [lap, reference].some((reading) => keys.some((key) => reading?.calculated?.includes(key)));
