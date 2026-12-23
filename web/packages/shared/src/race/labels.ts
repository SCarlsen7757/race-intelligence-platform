export type Point = readonly [x: number, y: number];

export const LABEL_WIDTH = 46;
export const LABEL_HEIGHT = 28;
/** From the middle of the circle to the nearest edge of every label. */
const OUTSIDE = 187;
const SPACE = 3;
const ROUNDS = 400;
const CLOSE_ENOUGH = 1e-4;

/** A place on the lap as a point on a circle: the start line is at the top, and the cars go clockwise. */
export function pointAt(share: number, radius: number): Point {
  const angle = share * 2 * Math.PI - Math.PI / 2;
  return [radius * Math.cos(angle), radius * Math.sin(angle)];
}

/** The middle of a label. Labels are wide, so at the sides they are further out. */
export function labelAt(share: number): Point {
  const [x, y] = pointAt(share, 1);
  const radius = OUTSIDE + (LABEL_WIDTH / 2) * Math.abs(x) + (LABEL_HEIGHT / 2) * Math.abs(y);
  return [x * radius, y * radius];
}

/** How far apart two labels have to be at a place, as a share of the circle. */
function needed(share: number): number {
  const [x, y] = pointAt(share, 1);
  const beside = (LABEL_WIDTH + SPACE) / Math.max(0.01, Math.abs(y));
  const above = (LABEL_HEIGHT + SPACE) / Math.max(0.01, Math.abs(x));
  return Math.min(beside, above) / (2 * Math.PI * Math.hypot(...labelAt(share)));
}

/**
 * Moves labels along the outside until none overlap.
 *
 * They keep their order, so the order of the labels is the order of the cars. Takes places in order
 * within one lap, which may go on past 1.
 */
export function spreadLabels(places: readonly number[]): readonly number[] {
  const spread = [...places];
  if (spread.length < 2) {
    return spread;
  }

  for (let round = 0, moved = 1; round < ROUNDS && moved > CLOSE_ENOUGH; round++) {
    moved = 0;
    for (let i = 0; i < spread.length; i++) {
      const next = (i + 1) % spread.length;
      const after = spread[next]! + (next === 0 ? 1 : 0);
      const short = needed((spread[i]! + after) / 2) - (after - spread[i]!);
      if (short > 0) {
        spread[i]! -= short / 2;
        spread[next]! += short / 2;
        moved = Math.max(moved, short);
      }
    }
  }

  return spread;
}
