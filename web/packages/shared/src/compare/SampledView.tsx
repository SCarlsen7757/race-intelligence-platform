import { TryAgain } from '../ui/TryAgain';
import { createContext, useContext, useMemo, type ReactNode } from 'react';
import type { StoredLapSamples } from '../history/contracts';
import type { StoredTiming } from '../stored/useStoredTiming';
import { useSim } from '../sim/sim';
import { ComparedPicker } from './ComparedPicker';
import {
  readPart,
  withChange,
  writePart,
  type CompareChange,
  type CompareSearch,
  type Part,
} from './comparison';
import type { CornerPart } from './cornerTimes';
import { ExportButton, exportKey } from './ExportButton';
import { insideOf } from './histogram';
import { joinReadings, type Reading } from './joinReadings';
import { readOver } from './lapRange';
import { contentOfCharts } from './lapsCsv';
import { conditionOn, writeSelection, type Selection } from './moments';
import { MomentsLabel } from './MomentsLabel';
import type { IsMoment, TraceReader } from './simLaps';
import type { StoredSessionData } from './storedSession';
import { useMoments } from './useMoments';
import { formatPlace, formatStretch, type Track } from './track';
import type { ComparedLaps } from './useComparedLaps';
import { useCountedLaps } from './useCountedLaps';
import { useLapSamples } from './useLapSamples';
import { useSettledCorners } from './useSettledCorners';

interface ShownLap {
  readonly samples: StoredLapSamples;
  /** Null when every sample counts. */
  readonly isMet: IsMoment | null;
}

/** What the charts count. */
interface Shown {
  /** Usually one, and otherwise all those that are counted together. */
  readonly lap: readonly ShownLap[];
  readonly reference: readonly ShownLap[] | null;
  /** As shares of the lap. Null is all of it. */
  readonly part: Part | null;
}

const ShownContext = createContext<Shown | null>(null);

/** What is marked in them. On its own, because it changes more often and nothing has to be counted again. */
interface Marks {
  readonly selection: Selection | null;
  /** Not zero for the marked samples of the lap. */
  readonly marks: Uint8Array | null;
  /** Not on many laps at once, because the marks are places on one of them. */
  readonly canMark: boolean;
  readonly onSelect: (selection: Selection | null) => void;
}

const MarksContext = createContext<Marks | null>(null);

export const useMarks = () => useContext(MarksContext)!;

/**
 * Two laps as they were recorded, or many of them on each side, or one part of them, for charts that count or compare the samples.
 * The charts are its children.
 */
export function SampledView({
  data,
  compared,
  search,
  shown,
  timing,
  onSearch,
  children,
}: {
  data: StoredSessionData;
  compared: ComparedLaps;
  search: CompareSearch;
  /** The charts on screen. Only what they need is loaded. */
  shown: readonly string[];
  /** Of the session. It says when the driver was in the pits. */
  timing: StoredTiming;
  onSearch: (change: CompareChange) => void;
  children: ReactNode;
}) {
  const { laps } = useSim();
  const { track, lap, lapFrom, reference, isOther, other } = compared;
  const over = readOver(search.over);
  const counted = useCountedLaps(data, compared, over, timing);
  const recordingId = lapFrom?.recordingId ?? null;
  const distributions = laps.distributions.charts.filter(({ id }) => shown.includes(id));
  const relations = laps.relations.charts.filter(({ id }) => shown.includes(id));
  const names = shown.join();
  const channels = useMemo(
    () => [
      ...new Set(
        [
          ...[...laps.distributions.charts, ...laps.relations.charts].filter(({ id }) =>
            names.split(',').includes(id),
          ),
          // Always, so that another choice does not load everything again.
          ...laps.conditions,
        ].flatMap(({ reader }) => reader.channels),
      ),
    ],
    [laps, names],
  );
  const own = useLapSamples(counted.lap, channels);
  const others = useLapSamples(counted.reference, channels);
  // What is marked stays in the address, for the lap itself.
  const found = useMoments(
    recordingId,
    lap?.number,
    over === null ? search : withChange(search, { moments: undefined }),
    {
      channels,
      samples: over === null ? (own.samples?.[0] ?? null) : null,
    },
  );
  const { condition, selection, moments } = found;
  const lapNumber = lap?.number;
  // The one that was asked for stays, while its session is loading.
  const referenceNumber = reference?.number ?? search.ref;
  const marks = useMemo(
    (): Marks => ({
      selection,
      marks: moments?.marks ?? null,
      canMark: over === null,
      // Names both laps, so that a link to the moments does not depend on what the defaults become.
      onSelect: (next) =>
        onSearch(
          next === null
            ? { moments: undefined }
            : { lap: lapNumber, ref: referenceNumber, moments: writeSelection(next) },
        ),
    }),
    [selection, moments, over, onSearch, lapNumber, referenceNumber],
  );
  const marked = readPart(track, search.part);
  const [from, to] = marked ?? [null, 0];
  const value = useMemo((): Shown | null => {
    const shownLap = (samples: StoredLapSamples): ShownLap => ({
      samples,
      isMet: condition && conditionOn(condition, samples),
    });

    return (
      own.samples && {
        lap: own.samples.map(shownLap),
        reference: others.samples && others.samples.map(shownLap),
        part: from === null ? null : [from / track.end, to / track.end],
      }
    );
  }, [own.samples, others.samples, condition, from, to, track]);

  const corners = useSettledCorners(compared);
  // Other laps that failed are not needed here.
  const cornersFailed = corners === null && compared.own.failed;

  const problem =
    compared.otherProblem ??
    counted.problem ??
    own.problem ??
    others.problem ??
    (cornersFailed ? 'The corners could not be loaded.' : null);
  const isLoading =
    problem === null &&
    (counted.isLoading ||
      own.samples === null ||
      (isOther && other === null) ||
      (counted.reference !== null && others.samples === null));
  const retry = () => {
    counted.retry?.();
    own.retry();
    others.retry();
    if (cornersFailed || compared.otherFailed) {
      compared.retry();
    }
  };

  return (
    <div className="sampled">
      <ComparedPicker data={data} compared={compared} onSearch={onSearch}>
        <MomentsLabel marked={found} onSearch={onSearch} />
        <label className="lap-picker__set">
          <span>Over</span>
          <select
            value={over ?? ONE_LAP}
            onChange={({ target }) => onSearch({ over: target.value || undefined })}
          >
            <option value={ONE_LAP}>The lap</option>
            <option value="stint">Its stint</option>
            <option value="all">All laps</option>
          </select>
        </label>
        <PartPicker track={track} corners={corners ?? []} marked={marked} onSearch={onSearch} />
        {laps.conditions.length > 0 && (
          <label className="lap-picker__set">
            <span>When</span>
            <select
              value={condition?.id ?? ALWAYS}
              onChange={({ target }) => onSearch({ when: target.value || undefined })}
            >
              <option value={ALWAYS}>Always</option>
              {laps.conditions.map(({ id, name }) => (
                <option key={id} value={id}>
                  {name}
                </option>
              ))}
            </select>
          </label>
        )}
        {over === null && (
          <ExportButton
            key={exportKey(compared)}
            data={data}
            compared={compared}
            content={contentOfCharts(distributions, relations)}
          />
        )}
      </ComparedPicker>
      <div className="compare__state">
        {counted.words !== null && <p>{counted.words}</p>}
        {isLoading && <p>Loading laps…</p>}
        <p role="status">{problem}</p>
        {(counted.retry !== null ||
          own.failed ||
          others.failed ||
          cornersFailed ||
          compared.otherFailed) && <TryAgain retry={retry} />}
      </div>
      {value !== null && (
        <ShownContext value={value}>
          <MarksContext value={marks}>{children}</MarksContext>
        </ShownContext>
      )}
    </div>
  );
}

const ONE_LAP = '';
const WHOLE_LAP = '';
const ALWAYS = '';

/** The whole lap, one corner, or what is marked on the traces. */
function PartPicker({
  track,
  corners,
  marked,
  onSearch,
}: {
  track: Track;
  corners: readonly CornerPart[];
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

/** Both sides as a chart reads them. Keep `reader` the same between renders. */
export function useReadings(reader: TraceReader) {
  const { lap, reference, part } = useContext(ShownContext)!;

  return useMemo(() => {
    const read = (laps: readonly ShownLap[]): Reading =>
      joinReadings(
        laps.map(({ samples, isMet }) => {
          const reading = reader.read(samples.channels, samples.sampleCount);
          const isInside = insideOf(reading, part);

          return {
            count: samples.sampleCount,
            reading: {
              ...reading,
              isInLap: insideOf(reading, null),
              isCounted: (at) => isInside(at) && (isMet === null || isMet(at)),
            },
          };
        }),
      );

    return {
      lap: read(lap),
      reference: reference && read(reference),
      /** What to say when there is nothing to count. */
      whyNone: (isRecorded: boolean): string =>
        !isRecorded
          ? 'Not recorded'
          : lap.some(({ isMet }) => isMet !== null)
            ? 'No such moments'
            : part !== null
              ? 'Not in this part'
              : lap.length > 1
                ? 'Not on these laps'
                : 'Not on this lap',
    };
  }, [reader, lap, reference, part]);
}

/** Whether some of these were worked out from others. */
export const isCalculated = (
  { lap, reference }: ReturnType<typeof useReadings>,
  keys: readonly string[],
): boolean =>
  [lap, reference].some((reading) => keys.some((key) => reading?.calculated?.includes(key)));
