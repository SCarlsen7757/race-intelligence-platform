import { turnAt } from '@race-intelligence/shared/compare/circuit.ts';
import { expect, it } from 'vitest';
import { STORED_LAPS } from './storedLaps';

const PLACES = 200;

it.each([1, -1])('a circuit is never drawn as in a mirror, whichever way z goes (%i)', (z) => {
  const around = Array.from({ length: PLACES + 1 }, (_, i) => (i / PLACES) * 2 * Math.PI);
  const outline = STORED_LAPS.map!.outline({
    values: {
      x: Float32Array.from(around, (angle) => 100 * Math.cos(angle)),
      z: Float32Array.from(around, (angle) => z * 100 * Math.sin(angle)),
      // To the right all the way, and a bit to the left on the way out of it.
      steering: Float32Array.from(around, (angle) => (angle < 1 ? -0.1 : 0.3)),
    },
  } as never);

  // Below zero is to the right.
  expect(turnAt(outline, 50, 5)).toBeLessThan(0);
});
