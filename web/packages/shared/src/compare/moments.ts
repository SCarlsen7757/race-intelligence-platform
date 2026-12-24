import type { StoredLapSamples } from '../history/contracts';
import type { Part } from './comparison';
import { insideOf } from './histogram';
import type { Condition, IsMoment, LapReading, SimLaps, TraceReader } from './simLaps';

/** From a value up to another one, which can both be infinite. The last value itself is not in it. */
export type Ends = readonly [from: number, to: number];

/** What was marked in a chart: a range of values, or in a scatter chart a range along both axes. */
export interface Selection {
  /** The chart's id. */
  readonly chart: string;
  /** Which of its rows or plots, such as one of the wheels. */
  readonly index: number;
  readonly x: Ends;
  readonly y: Ends | null;
}

/** How to find the marked moments on any lap. */
export interface MomentFinder {
  /** What was marked, for people. */
  readonly name: string;
  readonly reader: TraceReader;
  readonly find: (reading: LapReading) => IsMoment;
}

const BETWEEN = '_';

/** For the address. An end that is not there is left empty. */
export const writeSelection = ({ chart, index, x, y }: Selection): string =>
  [chart, index, ...[...x, ...(y ?? [])].map((end) => (Number.isFinite(end) ? end : ''))].join(
    BETWEEN,
  );

/** Null for anything that makes no sense, so that nothing is marked. */
export function readSelection(text: string | undefined): Selection | null {
  const [chart, index, ...ends] = (text ?? '').split(BETWEEN);
  const values = ends.map((end, i) =>
    end === '' ? (i % 2 === 0 ? -Infinity : Infinity) : Number(end),
  );
  const [fromX, toX, fromY, toY] = values;
  const isWhole = values.length === 2 || values.length === 4;
  if (!chart || !/^\d+$/.test(index ?? '') || !isWhole || values.some(Number.isNaN)) {
    return null;
  }

  return {
    chart,
    index: Number(index),
    x: [fromX!, toX!],
    y: values.length === 2 ? null : [fromY!, toY!],
  };
}

const seriesOf = (reading: LapReading, key: string): ArrayLike<number> =>
  reading.lines[key] ?? reading.steps[key] ?? [];

const isIn = (value: number | undefined, [from, to]: Ends) => value! >= from && value! < to;

const written = (value: number, digits: number) =>
  String(Number(value.toPrecision(digits))).replace('-', '\u2212');

/** Rounded, but never so much that another value a hundredth of the width away looks the same. */
export function writeWithin(value: number, width: number): string {
  const step = 10 ** Math.floor(Math.log10(width / 100));
  // Nothing to go by when the width is zero.
  return written(step > 0 ? Math.round(value / step) * step : value, 12);
}

/** Such as "Speed 100 to 120 km/h". */
function describe(name: string, unit: string, [from, to]: Ends): string {
  const range =
    from === -Infinity
      ? to === Infinity
        ? 'any'
        : `under ${written(to, 5)}`
      : to === Infinity
        ? `over ${written(from, 5)}`
        : `${writeWithin(from, to - from)} to ${writeWithin(to, to - from)}`;

  return `${name} ${range}${unit === '' || range === 'any' ? '' : ` ${unit}`}`;
}

/** Null when the chart is not there, or is of the other kind. */
export function finderOf(
  { distributions, relations }: Pick<SimLaps, 'distributions' | 'relations'>,
  { chart, index, x, y }: Selection,
): MomentFinder | null {
  if (y === null) {
    const distribution = distributions.charts.find(({ id }) => id === chart);
    const row = distribution?.rows[index];
    return distribution === undefined || row === undefined
      ? null
      : {
          name: describe(
            distribution.rows.length > 1 ? row.name : distribution.name,
            distribution.rows[0]!.unit,
            x,
          ),
          reader: distribution.reader,
          find: (reading) => {
            const values = seriesOf(reading, row.key);
            return (at) => isIn(values[at], x);
          },
        };
  }

  const relation = relations.charts.find(({ id }) => id === chart);
  const plot = relation?.plots[index];
  if (relation === undefined || plot === undefined) {
    return null;
  }

  const { name, plots, reader, when } = relation;
  const both = [
    describe(relation.x.name, relation.x.unit, x),
    describe(
      plots.length > 1 ? `${relation.y.name} ${plot.name}` : relation.y.name,
      relation.y.unit,
      y,
    ),
  ].join(', ');

  return {
    // The chart also leaves out samples, and only its name says which.
    name: when === undefined ? both : `${name}: ${both}`,
    reader,
    find: (reading) => {
      const [across, up] = [seriesOf(reading, plot.x), seriesOf(reading, plot.y)];
      const condition = when && seriesOf(reading, when.series);
      return (at) =>
        isIn(across[at], x) &&
        isIn(up[at], y) &&
        (condition === undefined || condition[at]! > when!.above);
    },
  };
}

/** What a simulator says of the samples of a lap. */
export const conditionOn = (
  { reader, is }: Condition,
  { channels, sampleCount }: StoredLapSamples,
): IsMoment => is(reader.read(channels, sampleCount));

/** The marked moments on one lap. */
export interface Moments {
  /** Not zero for the samples that are one. */
  readonly marks: Uint8Array;
  /** Where they are, as shares of the lap. */
  readonly stretches: readonly Part[];
  readonly seconds: number;
}

/** With more time than this between two samples, something is missing there. 0.56 - 0.31 is a little over 0.25. */
const LONGEST_STEP_SECONDS = 0.25 + 1e-6;

/**
 * How long each sample lasts. A clock can stand still for a few samples, when the simulator sends more often
 * than it moves the car. They then share the time until it goes on.
 *
 * What is missing is judged by when the samples were recorded. The other clock is rounded to when the car
 * was moved, and that can hide a gap.
 */
function lengthsOf({ time, recorded }: LapReading, count: number): Float64Array {
  const taken = recorded?.time ?? time;
  const lengths = new Float64Array(count);
  let first = 0;
  for (let next = 1; next < count; next++) {
    if (time[next] === time[first]) {
      continue;
    }

    const step = time[next]! - time[first]!;
    if (step > 0 && taken[next]! - taken[next - 1]! <= LONGEST_STEP_SECONDS) {
      lengths.fill(step / (next - first), first, next);
    }
    first = next;
  }

  return lengths;
}

/** Finds the moments on a lap, and only those that also meet the condition. */
export function momentsOf(
  { reader, find }: Pick<MomentFinder, 'reader' | 'find'>,
  condition: Condition | null,
  samples: StoredLapSamples,
): Moments {
  const reading = reader.read(samples.channels, samples.sampleCount);
  const { fraction } = reading;
  const isInLap = insideOf(reading, null);
  const isFound = find(reading);
  const isMet = condition === null ? () => true : conditionOn(condition, samples);
  const marks = Uint8Array.from({ length: samples.sampleCount }, (_, at) =>
    Number(isInLap(at) && isFound(at) && isMet(at)),
  );

  const lengths = lengthsOf(reading, samples.sampleCount);
  const stretches: [number, number][] = [];
  let seconds = 0;
  /** Whether the last stretch goes on until this sample. */
  let goesOn = false;
  marks.forEach((mark, at) => {
    if (mark === 0) {
      goesOn = false;
      return;
    }

    seconds += lengths[at]!;
    const isFollowed = lengths[at]! > 0 && isInLap(at + 1);
    const place = fraction[at]!;
    const next = isFollowed ? fraction[at + 1]! : Number.NaN;
    const ends = [place, next].filter((end) => !Number.isNaN(end));
    if (!Number.isNaN(place)) {
      const last = goesOn ? stretches.at(-1)! : ([place, place] as [number, number]);
      // The next one is further back when the car reverses.
      last[0] = Math.min(last[0], ...ends);
      last[1] = Math.max(last[1], ...ends);
      if (!goesOn) {
        stretches.push(last);
      }
    }
    goesOn = ends.length === 2;
  });

  return { marks, stretches, seconds };
}
