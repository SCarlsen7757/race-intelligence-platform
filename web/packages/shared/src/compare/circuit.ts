import type { Part } from './comparison';
import { extent } from './scale';
import type { LapTrace, MapColour, Outline, SimLaps } from './simLaps';

/** The part of a map that is drawn in one go. */
export interface Stroke {
  readonly part: Part;
  readonly colour: string;
  /** From 0 to 1. */
  readonly strength: number;
  /** In pixels. */
  readonly width: number;
}

/** A number beside the track. */
export interface MapNumber {
  readonly at: number;
  readonly text: string;
}

/** As many shades as can be told from each other. */
const SHADES = 8;
/** The lowest value has to be seen on the track too. */
const FAINTEST = 0.2;
/** As a share of the width. */
const ROOM = 0.1;
export const THIN = 5;
export const THICK = 9;

/** A place without one of its two values is not known at all. */
function known({ x, y }: Outline): Outline {
  const isKnown = (at: number) => !Number.isNaN(x[at]! + y[at]!);

  return {
    x: x.map((value, at) => (isKnown(at) ? value : Number.NaN)),
    y: y.map((value, at) => (isKnown(at) ? value : Number.NaN)),
  };
}

/** Puts a circuit in the middle of a space, as large as it can be, with north up. */
export function placedIn(
  outline: Outline,
  width: number,
  height: number,
  room: number,
): Outline | null {
  const { x, y } = known(outline);
  const [across, up] = [extent([x], 0, x.length - 1), extent([y], 0, y.length - 1)];
  if (across === null || up === null || width <= 2 * room || height <= 2 * room) {
    return null;
  }

  const scale = Math.min(
    (width - 2 * room) / (across[1] - across[0] || 1),
    (height - 2 * room) / (up[1] - up[0] || 1),
  );
  const middle = ([from, to]: readonly [number, number]) => (from + to) / 2;

  return {
    x: x.map((value) => width / 2 + (value - middle(across)) * scale),
    y: y.map((value) => height / 2 - (value - middle(up)) * scale),
  };
}

/** How wide a circuit is for its height, with some room around it for the numbers. */
export function shapeOf(outline: Outline): number | null {
  const { x, y } = known(outline);
  const [across, up] = [extent([x], 0, x.length - 1), extent([y], 0, y.length - 1)];
  if (across === null || up === null) {
    return null;
  }

  const width = across[1] - across[0];
  return (width * (1 + ROOM)) / (up[1] - up[0] + width * ROOM);
}

/** The place in a line that goes round and round. */
const wrapped = (at: number, end: number) => ((at % end) + end) % end;

/** The place on the lap of one that can be past the line. */
export const onLap = (at: number, end: number): number =>
  at >= 0 && at <= end ? at : wrapped(at, end);

/**
 * The place on the track that is closest to a point, and how far it is from it. Null when none is known.
 * A part can go on over the line, and then its places are below zero or past the end.
 */
export function closestTo(
  { x, y }: Outline,
  [left, top]: readonly [number, number],
  [from, to]: Part,
): { readonly at: number; readonly distance: number } | null {
  let closest: { at: number; distance: number } | null = null;
  for (let at = from; at <= to; at++) {
    const place = onLap(at, x.length - 1);
    const distance = Math.hypot(x[place]! - left, y[place]! - top);
    if (distance < (closest?.distance ?? Infinity)) {
      closest = { at, distance };
    }
  }

  return closest;
}

/**
 * What is marked from one place to another, where the second can be past the line. A part cannot go
 * over the line, so then it is the longer side of it. Null when they are the same place.
 */
export function partBetween(anchor: number, at: number, end: number): Part | null {
  const [from, to] = [Math.min(anchor, at), Math.max(anchor, at)];
  if (from === to) {
    return null;
  }
  if (from >= 0 && to <= end) {
    return [from, to];
  }

  const line = from < 0 ? 0 : end;
  return line - from > to - line
    ? [Math.max(0, wrapped(from, end)), end]
    : [0, Math.min(end, to - line)];
}

/**
 * How far the track turns at a place, measured over some places to each side. Above zero is to the
 * left when up is positive, and to the right on a screen, where down is.
 */
export function turnAt({ x, y }: Outline, at: number, reach: number): number {
  const end = x.length - 1;
  const [before, after] = [wrapped(at - reach, end), wrapped(at + reach, end)];
  const [aX, aY] = [x[at]! - x[before]!, y[at]! - y[before]!];
  const [bX, bY] = [x[after]! - x[at]!, y[after]! - y[at]!];

  return Math.atan2(aX * bY - aY * bX, aX * bX + aY * bY);
}

/** Where a corner turns the most. */
export function sharpestIn(outline: Outline, [from, to]: Part, reach: number): number {
  let sharpest = from;
  let most = 0;
  for (let at = from; at < to; at++) {
    const turn = Math.abs(turnAt(outline, at, reach));
    if (turn > most) {
      [sharpest, most] = [at, turn];
    }
  }

  return sharpest;
}

/** A point beside the track, on the outside of the turn. Null where the track is not known. */
export function beside(
  outline: Outline,
  at: number,
  reach: number,
  distance: number,
): readonly [number, number] | null {
  const { x, y } = outline;
  const end = x.length - 1;
  const [before, after] = [wrapped(at - reach, end), wrapped(at + reach, end)];
  const [alongX, alongY] = [x[after]! - x[before]!, y[after]! - y[before]!];
  const side = ((turnAt(outline, at, reach) > 0 ? 1 : -1) * distance) / Math.hypot(alongX, alongY);

  const place = [x[at]! + alongY * side, y[at]! - alongX * side] as const;

  return place.some(Number.isNaN) ? null : place;
}

/** Puts places next to each other together, as long as they look the same. */
function strokesOf(
  end: number,
  look: (at: number) => Omit<Stroke, 'part'> | null,
): readonly Stroke[] {
  const strokes: Stroke[] = [];
  for (let at = 0; at < end; at++) {
    const found = look(at);
    const last = strokes.at(-1);
    if (found === null) {
      continue;
    }

    if (last?.part[1] === at && last.colour === found.colour && last.strength === found.strength) {
      strokes[strokes.length - 1] = { ...last, part: [last.part[0], at + 1] };
    } else {
      strokes.push({ ...found, part: [at, at + 1] });
    }
  }

  return strokes;
}

/** Where time was lost and won. The losses are also wider, so that they can be told without the colour. */
export function strokesOfTime(strengths: readonly number[], end: number): readonly Stroke[] {
  return strokesOf(end, (at) => {
    const strength = strengths[Math.floor((at / end) * strengths.length)]!;
    return strength === 0
      ? null
      : {
          colour: strength > 0 ? '--lost' : '--won',
          strength: Math.abs(strength),
          width: strength > 0 ? THICK : THIN,
        };
  });
}

/** The rows of a colour choice, on a lap. */
export function strokesOfRows(
  sim: Pick<SimLaps, 'rows'>,
  { rows }: MapColour,
  lap: LapTrace,
): readonly Stroke[] {
  return rows.flatMap((key, i) => {
    const row = sim.rows.find((candidate) => candidate.key === key)!;
    const values = lap.values[key]!;
    const [low, high] = valuesOf(sim, key, lap) ?? [0, 0];

    return strokesOf(values.length - 1, (at) => {
      const value = values[at]!;
      // The same all the way, but still only where it was recorded.
      const share = high === low && !Number.isNaN(value) ? 1 : (value - low) / (high - low);
      // A foot that rests on a pedal rounds to nothing.
      const shade = Math.round(share * SHADES) / SHADES;
      if (Number.isNaN(shade) || (row.fill === true && shade <= 0)) {
        return null;
      }

      return {
        colour: row.colour,
        strength: row.fill === true ? shade : FAINTEST + (1 - FAINTEST) * shade,
        // Two at once are both to be seen, and told from each other without the colour.
        width: i === 0 && rows.length > 1 ? THICK : THIN,
      };
    });
  });
}

/** The lowest and highest value of a row: those of its scale, or else those on the lap. */
export function valuesOf(
  { rows }: Pick<SimLaps, 'rows'>,
  key: string,
  lap: LapTrace,
): readonly [number, number] | null {
  const range = rows.find((row) => row.key === key)?.range;
  const values = lap.values[key]!;

  return typeof range === 'object' ? range : extent([values], 0, values.length - 1);
}

/** What a value that jumps is, in the middle of every stretch where it stays the same. */
export function numbersOf(values: ArrayLike<number>): readonly MapNumber[] {
  const numbers: MapNumber[] = [];
  let from = 0;
  for (let at = 1; at <= values.length; at++) {
    if (at === values.length || values[at] !== values[from]) {
      if (!Number.isNaN(values[from]!)) {
        numbers.push({ at: Math.floor((from + at - 1) / 2), text: String(values[from]) });
      }
      from = at;
    }
  }

  return numbers;
}
