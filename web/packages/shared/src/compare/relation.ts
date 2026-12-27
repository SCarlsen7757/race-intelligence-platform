import { commonEnds, inOrder, middleOf, seriesOf } from './histogram';
import type { IsMoment, LapReading, Relation, RelationAxis } from './simLaps';

/** Samples where both values are known. */
export interface Points {
  /** Which samples of the lap they are. */
  readonly at: readonly number[];
  readonly x: Float64Array;
  readonly y: Float64Array;
}

/** Places on a line. NaN where it is broken. */
export type Line = readonly (readonly [number, number])[];

export function pointsOf(
  reading: Pick<LapReading, 'lines' | 'steps'>,
  plot: Pick<Relation['plots'][number], 'x' | 'y'>,
  isCounted: IsMoment,
  when?: Relation['when'],
): Points {
  const [x, y] = [seriesOf(reading, plot.x), seriesOf(reading, plot.y)];
  const condition = when && seriesOf(reading, when.series);
  const known = Array.from({ length: x.length }, (_, i) => i).filter(
    (i) =>
      isCounted(i) &&
      !Number.isNaN(x[i]! + y[i]!) &&
      (condition === undefined || condition[i]! > when!.above),
  );

  return {
    at: known,
    x: Float64Array.from(known, (i) => x[i]!),
    y: Float64Array.from(known, (i) => y[i]!),
  };
}

/** This share of the values at each end does not count for the scale. One bump would take most of the room. */
const RARE = 0.001;
/** A little more, so that the outermost can be seen. */
const ROOM = 0.03;

/** The ends of an axis for all of these together. Null when there are no values. */
export function rangeOf(
  { range }: Pick<RelationAxis, 'range'>,
  series: readonly Float64Array[],
): readonly [number, number] | null {
  const known = series.map(inOrder).filter(({ length }) => length > 0);
  if (known.length === 0) {
    return null;
  }
  if (typeof range === 'object') {
    return range;
  }

  const [low, high] = commonEnds(known, RARE);
  if (range === 'centred') {
    const furthest = Math.max(Math.abs(low), Math.abs(high)) * (1 + ROOM) || 1;
    return [-furthest, furthest];
  }

  const room = (high - low) * ROOM || 1;
  return [low - room, high + room];
}

const BINS = 30;
/** With fewer the middle one says nothing. */
const LEAST = 8;

/** The middle value along the way, in steps of the same size. */
export function middleLine(
  { x, y }: Pick<Points, 'x' | 'y'>,
  [from, to]: readonly [number, number],
): Line {
  const bins = Array.from({ length: BINS }, (): { x: number[]; y: number[] } => ({ x: [], y: [] }));
  x.forEach((value, i) => {
    const bin = bins[Math.floor(((value - from) / (to - from)) * BINS)];
    bin?.x.push(value);
    bin?.y.push(y[i]!);
  });

  return bins.map((bin) =>
    bin.x.length < LEAST
      ? [Number.NaN, Number.NaN]
      : [middleOf(inOrder(bin.x)), middleOf(inOrder(bin.y))],
  );
}

const DIRECTIONS = 36;
/** So many are at least as far out as the line. One or two can be a bump. */
const REACHED = 3;

/**
 * How far it reaches from zero in every direction, all the way round.
 *
 * It goes through the sample that only a few others are further out than. A share of the time would not
 * do, because it would pull the line in where the car also drove a long time without using the grip.
 */
export function reachLine({ x, y }: Pick<Points, 'x' | 'y'>): Line {
  const far = Array.from({ length: DIRECTIONS }, (): number[] => []);
  const distance = (i: number) => Math.hypot(x[i]!, y[i]!);
  x.forEach((value, i) => {
    // At zero there is no direction.
    if (distance(i) > 0) {
      const turn = Math.atan2(y[i]!, value) / (2 * Math.PI) + 1;
      far[Math.round(turn * DIRECTIONS) % DIRECTIONS]!.push(i);
    }
  });
  const line = far.map((samples): readonly [number, number] => {
    if (samples.length < LEAST) {
      return [Number.NaN, Number.NaN];
    }

    const at = samples.sort((a, b) => distance(b) - distance(a))[REACHED - 1]!;
    return [x[at]!, y[at]!];
  });

  return [...line, line[0]!];
}

/** The line of one lap. Empty when only its dots are drawn. */
export const lineOf = (
  line: Relation['line'],
  points: Points,
  across: readonly [number, number],
): Line =>
  ({
    middle: () => middleLine(points, across),
    reach: () => reachLine(points),
    none: () => [],
  })[line]();

/** Whether a place has no other beside it. A line that ends where it began goes on from its last place. */
export function isAlone(line: Line, i: number): boolean {
  const isKnown = (at: number) => line[at] !== undefined && !Number.isNaN(line[at][0]);
  const last = line.length - 1;
  const isClosed = last > 0 && line[0] === line[last];

  return (
    !isKnown(isClosed && i === 0 ? last - 1 : i - 1) && !isKnown(isClosed && i === last ? 1 : i + 1)
  );
}

/** Makes a scale longer at both ends, until these are on it too. */
export function including(
  [from, to]: readonly [number, number],
  values: readonly number[],
): readonly [number, number] {
  const more = Math.max(
    0,
    ...values
      .filter((value) => !Number.isNaN(value))
      .map((value) => Math.max(from - value, value - to)),
  );

  return [from - more, to + more];
}
