import type { Part } from './comparison';
import type { Outline } from './simLaps';
import { beside, placedIn, THIN, type MapNumber, type Stroke } from './circuit';
import { canvasFont } from './useCanvas';

export interface TrackMapDrawing {
  readonly outline: Outline;
  readonly strokes: readonly Stroke[];
  readonly numbers: readonly MapNumber[];
  /** Where the marked moments are. */
  readonly marked: readonly Part[];
  readonly part: Part | null;
  /** How many places to each side the direction of the track is measured over. */
  readonly reach: number;
}

/** For the numbers outside the track. */
const ROOM = 26;
const NUMBER_DISTANCE = 17;
/** Numbers closer than this are over each other. */
const BETWEEN_NUMBERS = 17;
const MARKED = 19;
/** Around the marked moments: wider than the widest colour, with some dark between them. */
const EDGE = 16;
const CURSOR = 11;

export const placedOn = (outline: Outline, width: number, height: number) =>
  placedIn(outline, width, height, ROOM);

/** Draws a circuit with what happened on it. */
export function drawTrackMap(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  { outline, strokes, numbers, marked, part, reach }: TrackMapDrawing,
): void {
  const track = placedOn(outline, width, height);
  if (track === null) {
    return;
  }

  const { x, y } = track;
  const end = x.length - 1;
  const follow = ([from, to]: Part) => {
    g.beginPath();
    for (let at = from; at <= to; at++) {
      if (Number.isNaN(x[at]!)) {
        continue;
      }
      if (at === from || Number.isNaN(x[at - 1]!)) {
        g.moveTo(x[at]!, y[at]!);
      } else {
        g.lineTo(x[at]!, y[at]!);
      }
    }
  };
  /** A line straight over the track. */
  const across = (at: number, length: number) => {
    const [left, right] = [beside(track, at, 1, length / 2), beside(track, at, 1, -length / 2)];
    if (left === null || right === null) {
      return;
    }

    g.beginPath();
    g.moveTo(...left);
    g.lineTo(...right);
    g.stroke();
  };

  g.lineJoin = 'round';
  if (part !== null) {
    follow(part);
    g.lineWidth = MARKED;
    g.strokeStyle = colour('--grid');
    g.stroke();
  }

  // An edge on both sides of the track, because the track itself is as light where it shows a high value.
  for (const [width, name] of [
    [EDGE, '--ink'],
    [EDGE - 4, '--ground'],
  ] as const) {
    g.lineWidth = width;
    g.strokeStyle = colour(name);
    for (const stretch of marked) {
      follow(stretch);
      g.stroke();
    }
  }

  follow([0, end]);
  // Only when both ends are known, or it would be a straight across the circuit.
  if (!Number.isNaN(x[end]!) && !Number.isNaN(x[0]!)) {
    g.lineTo(x[0]!, y[0]!);
  }
  g.lineWidth = THIN;
  g.strokeStyle = colour('--rule');
  g.stroke();

  for (const stroke of strokes) {
    follow(stroke.part);
    g.lineWidth = stroke.width;
    // The same behind all of it, or a wide and faint one would have a stripe along its middle.
    g.strokeStyle = colour('--rule');
    g.stroke();
    g.globalAlpha = stroke.strength;
    g.strokeStyle = colour(stroke.colour);
    g.stroke();
    g.globalAlpha = 1;
  }

  g.strokeStyle = colour('--ink');
  g.lineWidth = 1.5;
  part?.forEach((at) => across(at, MARKED));

  // The line, and beside it the way they drive.
  g.lineWidth = 3;
  across(0, MARKED);
  const [ahead, start] = [Math.min(end, reach), beside(track, 0, reach, NUMBER_DISTANCE)];
  const direction = Math.atan2(y[ahead]! - y[0]!, x[ahead]! - x[0]!);
  g.fillStyle = colour('--ink');
  if (start !== null) {
    g.save();
    g.translate(...start);
    g.rotate(direction);
    g.beginPath();
    g.moveTo(8, 0);
    g.lineTo(-4, -5);
    g.lineTo(-4, 5);
    g.fill();
    g.restore();
  }

  g.font = canvasFont(g.canvas);
  g.textAlign = 'center';
  g.textBaseline = 'middle';
  g.lineWidth = 3;
  g.strokeStyle = colour('--ground');
  const written: (readonly [number, number])[] = start === null ? [] : [start];
  for (const { at, text } of numbers) {
    const place = beside(track, at, reach, NUMBER_DISTANCE);
    const isFree =
      place !== null &&
      written.every(
        ([left, top]) => Math.hypot(place[0] - left, place[1] - top) >= BETWEEN_NUMBERS,
      );
    if (isFree) {
      g.strokeText(text, ...place);
      g.fillText(text, ...place);
      written.push(place);
    }
  }
}

/** Draws where the cursor is, over the circuit. */
export function drawMapCursor(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  outline: Outline,
  at: number | null,
): void {
  const track = at === null ? null : placedOn(outline, width, height);
  if (track === null || Number.isNaN(track.x[at!]!)) {
    return;
  }

  const square = (size: number, name: string) => {
    g.fillStyle = colour(name);
    g.fillRect(track.x[at!]! - size / 2, track.y[at!]! - size / 2, size, size);
  };
  square(CURSOR + 4, '--ground');
  square(CURSOR, '--ink');
}
