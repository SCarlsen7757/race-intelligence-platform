import type { Part } from './comparison';
import { inOrder, insideOf, middleOf } from './histogram';
import type { LapReading, RelationAxis } from './simLaps';

/** Samples where both values are known. */
export interface Points {
  readonly x: Float64Array;
  readonly y: Float64Array;
}

/** Places on a line. NaN where it is broken. */
export type Line = readonly (readonly [number, number])[];

export function pointsOf(
  reading: LapReading,
  { x, y }: { readonly x: string; readonly y: string },
  part: Part | null,
): Points {
  const [across, up] = [x, y].map((key) => reading.lines[key] ?? reading.steps[key] ?? []);
  const isInside = insideOf(reading, part);
  const known = Array.from({ length: across!.length }, (_, i) => i).filter(
    (i) => isInside(i) && !Number.isNaN(across![i]! + up![i]!),
  );

  return {
    x: Float64Array.from(known, (i) => across![i]!),
    y: Float64Array.from(known, (i) => up![i]!),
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
  if (Array.isArray(range)) {
    return range as unknown as readonly [number, number];
  }

  const low = Math.min(...known.map((sorted) => sorted[Math.floor(sorted.length * RARE)]!));
  const high = Math.max(
    ...known.map((sorted) => sorted[Math.ceil(sorted.length * (1 - RARE)) - 1]!),
  );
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
export function middleLine({ x, y }: Points, [from, to]: readonly [number, number]): Line {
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
/** So much of the time in each direction it is closer to zero than the line. */
const REACHED = 0.98;

/** How far it reaches from zero in every direction, all the way round. */
export function reachLine({ x, y }: Points): Line {
  const far = Array.from({ length: DIRECTIONS }, (): number[] => []);
  x.forEach((value, i) => {
    const turn = Math.atan2(y[i]!, value) / (2 * Math.PI) + 1;
    far[Math.round(turn * DIRECTIONS) % DIRECTIONS]!.push(Math.hypot(value, y[i]!));
  });
  const line = far.map((distances, i): readonly [number, number] => {
    const reach =
      distances.length < LEAST
        ? Number.NaN
        : inOrder(distances)[Math.ceil(distances.length * REACHED) - 1]!;
    const angle = (i / DIRECTIONS) * 2 * Math.PI;

    return [reach * Math.cos(angle), reach * Math.sin(angle)];
  });

  return [...line, line[0]!];
}
