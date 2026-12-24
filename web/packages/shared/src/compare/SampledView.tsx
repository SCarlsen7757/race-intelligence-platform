import { createContext, useContext, useMemo, useState, type ReactNode } from 'react';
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
import { formatPlace, formatStretch } from './track';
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
  const [attempt, setAttempt] = useState(0);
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
  const own = useLapSamples(session.sessionId, lap?.number, channels, attempt);
  const others = useLapSamples(
    isOther ? (other?.id ?? null) : session.sessionId,
    reference?.number,
    channels,
    attempt,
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

  const problem = compared.otherFailed
    ? 'The session of the reference could not be loaded.'
    : (own.problem ??
      others.problem ??
      (compared.own.failed ? 'The corners could not be loaded.' : null));
  const isLoading =
    problem === null &&
    (own.samples === null ||
      (isOther && other === null) ||
      (reference !== null && others.samples === null));
  const samplesFailed = own.failed || others.failed;
  const retry = () => {
    if (samplesFailed) {
      setAttempt(attempt + 1);
    }
    if (compared.own.failed) {
      compared.retry();
    }
  };

  return (
    <div className="sampled">
      <ComparedPicker session={session} compared={compared} onSearch={onSearch}>
        <PartPicker compared={compared} marked={marked} onSearch={onSearch} />
      </ComparedPicker>
      <div className="compare__state" role="status">
        {isLoading && <p>Loading laps…</p>}
        {problem !== null && <p>{problem}</p>}
        {(samplesFailed || compared.own.failed) && (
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

/** The whole lap, one corner, or what is marked on the traces. */
function PartPicker({
  compared: { track, entries, own },
  marked,
  onSearch,
}: {
  compared: ComparedLaps;
  marked: Part | null;
  onSearch: (change: CompareChange) => void;
}) {
  const { laps } = useSim();
  // Not from a slower lap while the fastest is still loading, because the corners would then move.
  const fastest = cornerCandidates(entries).find(
    (lap) => !own.refused.has(lap) && own.traces.get(lap) !== null,
  );
  const isReady = fastest !== undefined && own.traces.has(fastest);
  const corners = useMemo(
    () => (isReady ? cornerParts(laps, track, entries, own.traces) : null) ?? [],
    [isReady, laps, track, entries, own.traces],
  );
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
