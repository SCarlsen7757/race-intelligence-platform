import { createContext, useCallback, useContext, useMemo, type ReactNode } from 'react';
import { formatNumber } from '../format/format';
import type { StoredLapSamples, StoredSession } from '../history/contracts';
import type { Chart } from '../layout/catalogue';
import type { SimDefinition } from '../sim/sim';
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
import { drawHistogram, type HistogramDrawing } from './drawHistogram';
import { binsFor, inOrder, insideOf, middleOf, sharesBetween, sharesOf } from './histogram';
import type { Distribution, LapReading, TraceRow } from './simLaps';
import { formatPlace, formatStretch, type Track } from './track';
import type { ComparedLaps } from './useComparedLaps';
import { colours, useCanvas } from './useCanvas';
import { useLapSamples } from './useLapSamples';

interface Shown {
  readonly lap: StoredLapSamples;
  readonly reference: StoredLapSamples | null;
  /** As shares of the lap. Null is all of it. */
  readonly part: Part | null;
}

const ShownContext = createContext<Shown | null>(null);

/** Shows how often each value came on two laps, or on one part of them. The charts are its children. */
export function HistogramView({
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
        laps.distributions.charts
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
    <div className="histograms">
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

/** One row of one lap: the values in the chosen part, in order. */
function valuesOf({ key }: TraceRow, reading: LapReading, part: Part | null): Float64Array {
  const values = reading.lines[key] ?? reading.steps[key] ?? [];
  const isInside = insideOf(reading, part);

  return inOrder(Float64Array.from(values).filter((_, at) => isInside(at)));
}

/** A little over the highest bin, so that its top can be seen. */
const ROOM = 1.05;

function useHistograms({ rows, reader, limits }: Distribution) {
  const shown = useContext(ShownContext)!;

  return useMemo(() => {
    const read = ({ channels, sampleCount }: StoredLapSamples) =>
      reader.read(channels, sampleCount);
    const lap = read(shown.lap);
    const reference = shown.reference && read(shown.reference);
    const all = rows.map((row) => ({
      row,
      lap: valuesOf(row, lap, shown.part),
      reference: reference && valuesOf(row, reference, shown.part),
    }));
    const bins = binsFor(
      rows[0]!,
      all.flatMap((each) => [each.lap, ...(each.reference === null ? [] : [each.reference])]),
    );
    if (bins === null) {
      return null;
    }

    const share = (sorted: Float64Array | null) =>
      sorted === null || sorted.length === 0 ? null : sharesOf(sorted, bins);
    const shares = all.map((each) => ({ lap: share(each.lap), reference: share(each.reference) }));
    const highest =
      Math.max(...shares.flatMap((each) => [...(each.lap ?? []), ...(each.reference ?? [])])) *
        ROOM || 1;
    const numbers = (sorted: Float64Array | null, { decimals = 0 }: TraceRow): readonly string[] =>
      sorted === null || sorted.length === 0
        ? []
        : limits === undefined
          ? [formatNumber(middleOf(sorted), decimals)]
          : sharesBetween(sorted, limits).map((percent) => percent.toFixed(0));

    return {
      isCalculated: [lap, reference].some((reading) =>
        rows.some(({ key }) => reading?.calculated?.includes(key) === true),
      ),
      rows: all.map((each, i) => ({
        row: each.row,
        lap: numbers(each.lap, each.row),
        reference: numbers(each.reference, each.row),
        drawing: { bins, ...shares[i]!, highest, ...(limits && { limits }) },
      })),
    };
  }, [shown, rows, reader, limits]);
}

function Histogram({ distribution }: { distribution: Distribution }) {
  const found = useHistograms(distribution);
  const { name, rows } = distribution;
  if (found === null) {
    return (
      <p className="pane__missing">
        <b>{name}</b> Not recorded
      </p>
    );
  }

  return (
    <div className="histogram">
      <h2>
        {name} <small>{rows[0]!.unit}</small>
        {found.isCalculated && <small> Calculated</small>}
      </h2>
      <div className="histogram__rows" data-many={rows.length > 1}>
        {found.rows.map(({ row, lap, reference, drawing }) => (
          <section key={row.key} aria-label={rows.length > 1 ? row.name : undefined}>
            <p>
              {rows.length > 1 && <span>{row.name.split(' ').at(-1)}</span>}
              {lap.length === 0 ? <small>Not recorded</small> : <b>{lap.join('\u2002')}</b>}
              {reference.length > 0 && (
                <small>
                  <span className="visually-hidden">Reference </span>
                  {reference.join('\u2002')}
                </small>
              )}
            </p>
            <HistogramCanvas drawing={drawing} />
          </section>
        ))}
      </div>
    </div>
  );
}

function HistogramCanvas({ drawing }: { drawing: HistogramDrawing }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawHistogram(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
}

const chartsOfSim = new WeakMap<SimDefinition, readonly Chart<unknown>[]>();

/** The simulator's distributions, as charts for a tab. */
export function histogramCharts(sim: SimDefinition): readonly Chart<unknown>[] {
  const known = chartsOfSim.get(sim);
  if (known !== undefined) {
    return known;
  }

  const charts = sim.laps.distributions.charts.map((distribution): Chart<unknown> => ({
    id: distribution.id,
    name: distribution.name,
    subject: 'Histograms',
    about: distribution.rows[0]!.about,
    least: distribution.rows.length > 1 ? { width: 260, height: 220 } : { width: 200, height: 120 },
    Component: () => <Histogram distribution={distribution} />,
  }));
  chartsOfSim.set(sim, charts);
  return charts;
}
