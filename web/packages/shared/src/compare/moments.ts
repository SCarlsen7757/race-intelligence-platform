import type { StoredLapSamples } from '../history/contracts';
import type { Part } from './comparison';
import { insideOf } from './histogram';
import type { LapReading, SimLaps, TraceReader } from './simLaps';

type Ends = readonly [from: number, to: number];

/** What was marked in a chart: a range of values, or in a scatter chart a range along both axes. */
export interface Selection {
  /** The chart's id. */
  readonly chart: string;
  /** Which of its rows or plots, such as one of the wheels. */
  readonly index: number;
  readonly x: Ends;
  readonly y: Ends | null;
}

/** Says of each sample of a lap whether it is one of some moments. */
export type IsMoment = (at: number) => boolean;

/** How to find the marked moments on any lap. */
export interface MomentFinder {
  /** What was marked, for people. */
  readonly name: string;
  readonly reader: TraceReader;
  readonly find: (reading: LapReading) => IsMoment;
}

const BETWEEN = '_';
/** Finer than a pixel on any screen. */
const DIGITS = 5;

export const writeSelection = ({ chart, index, x, y }: Selection): string =>
  [chart, index, ...[...x, ...(y ?? [])].map((end) => Number(end.toPrecision(DIGITS)))].join(
    BETWEEN,
  );

/** Null for anything that makes no sense, so that nothing is marked. */
export function readSelection(text: string | undefined): Selection | null {
  const [chart, ...rest] = (text ?? '').split(BETWEEN);
  const [index, fromX, toX, fromY, toY] = rest.map(Number);
  const isWhole = rest.length === 3 || rest.length === 5;
  if (!chart || !isWhole || rest.some((number) => number === '' || !Number.isFinite(+number))) {
    return null;
  }

  return {
    chart,
    index: index!,
    x: [fromX!, toX!],
    y: fromY === undefined ? null : [fromY, toY!],
  };
}

const seriesOf = (reading: LapReading, key: string): ArrayLike<number> =>
  reading.lines[key] ?? reading.steps[key] ?? [];

const isIn = (value: number | undefined, [from, to]: Ends) => value! >= from && value! <= to;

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
          name: distribution.rows.length > 1 ? row.name : distribution.name,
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
  return {
    name: plots.length > 1 ? `${name}, ${plot.name}` : name,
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

/** Which samples of a lap the moments are. */
export function momentsOf(
  { reader, find }: Pick<MomentFinder, 'reader' | 'find'>,
  { channels, sampleCount }: StoredLapSamples,
): { readonly fraction: ArrayLike<number>; readonly isMoment: IsMoment } {
  const reading = reader.read(channels, sampleCount);
  const isInLap = insideOf(reading, null);
  const isFound = find(reading);

  return { fraction: reading.fraction, isMoment: (at) => isInLap(at) && isFound(at) };
}

/** Moments with less than this between them, as a share of the lap, are one stretch. */
const TOGETHER = 0.001;

/** Where on the lap the moments are, as shares of it. */
export function stretchesOf(fraction: ArrayLike<number>, isMoment: IsMoment): readonly Part[] {
  const stretches: [number, number][] = [];
  for (let at = 0; at < fraction.length; at++) {
    const place = fraction[at]!;
    if (Number.isNaN(place) || !isMoment(at)) {
      continue;
    }

    const last = stretches.at(-1);
    if (last !== undefined && place - last[1] <= TOGETHER) {
      last[1] = Math.max(last[1], place);
    } else {
      stretches.push([place, place]);
    }
  }

  return stretches;
}
