export type Point = readonly [x: number, y: number];

/** Where a row of labels goes round the circle, and how large they are. */
export interface LabelRing {
  readonly width: number;
  readonly height: number;
  /** From the middle of the circle to the nearest edge of every label. */
  readonly radius: number;
  /** Between two labels. */
  readonly space: number;
}

/** The cars on the track, outside the circle. */
export const TRACK_LABELS: LabelRing = { width: 46, height: 28, radius: 187, space: 3 };
/** The same when there are too many cars for that. There is only room for the name. */
export const SMALL_TRACK_LABELS: LabelRing = {
  width: 31,
  height: 12,
  radius: 187,
  space: 1.5,
};
/** The cars in the pits, inside it. */
export const PIT_LABELS: LabelRing = { width: 24, height: 10, radius: 92, space: 3 };

const ROUNDS = 400;
// More than half of what is missing, for both, because the next ones push them back again.
const PUSH = 0.9;
const CLOSE_ENOUGH = 1e-4;

/** A place on the lap as a point on a circle: the start line is at the top, and the cars go clockwise. */
export function pointAt(share: number, radius: number): Point {
  const angle = share * 2 * Math.PI - Math.PI / 2;
  return [radius * Math.cos(angle), radius * Math.sin(angle)];
}

/** How far out the middle of a label is. Labels are wide, so at the sides they are further out. */
const labelRadius = ({ radius, width, height }: LabelRing, x: number, y: number): number =>
  radius + (width / 2) * Math.abs(x) + (height / 2) * Math.abs(y);

/** The middle of a label. */
export function labelAt(share: number, ring: LabelRing): Point {
  const [x, y] = pointAt(share, 1);
  const radius = labelRadius(ring, x, y);
  return [x * radius, y * radius];
}

/** The place nearest to a point. Of those equally near it is the last one, which is drawn on top. */
export function nearest(at: Point, places: readonly Point[]): number {
  const far = places.map(([x, y]) => Math.hypot(at[0] - x, at[1] - y));
  return far.lastIndexOf(Math.min(...far));
}

/** How far apart two labels have to be at a place, as a share of the circle. */
function needed(share: number, ring: LabelRing): number {
  const [x, y] = pointAt(share, 1);
  const beside = (ring.width + ring.space) / Math.max(0.01, Math.abs(y));
  const above = (ring.height + ring.space) / Math.max(0.01, Math.abs(x));
  return Math.min(beside, above) / (2 * Math.PI * labelRadius(ring, x, y));
}

const PARTS = 720;

/** How many labels fit round the circle without overlapping. */
export function roomFor(ring: LabelRing): number {
  let room = 0;
  for (let i = 0; i < PARTS; i++) {
    room += 1 / PARTS / needed(i / PARTS, ring);
  }

  return Math.floor(room);
}

const TRACK_ROOM = roomFor(TRACK_LABELS);

/** The labels for so many cars, with one place for the driver after a stop. */
export const trackLabels = (cars: number): LabelRing =>
  cars < TRACK_ROOM ? TRACK_LABELS : SMALL_TRACK_LABELS;

/**
 * Moves labels along the outside until none overlap.
 *
 * They keep their order, so the order of the labels is the order of the cars. Takes places in order
 * within one lap, which may go on past 1.
 */
export function spreadLabels(places: readonly number[], ring: LabelRing): readonly number[] {
  const spread = [...places];
  if (spread.length < 2) {
    return spread;
  }

  for (let round = 0, moved = 1; round < ROUNDS && moved > CLOSE_ENOUGH; round++) {
    moved = 0;
    for (let i = 0; i < spread.length; i++) {
      const next = (i + 1) % spread.length;
      const after = spread[next]! + (next === 0 ? 1 : 0);
      const short = needed((spread[i]! + after) / 2, ring) - (after - spread[i]!);
      if (short > 0) {
        spread[i]! -= short * PUSH;
        spread[next]! += short * PUSH;
        moved = Math.max(moved, short);
      }
    }
  }

  return spread;
}
