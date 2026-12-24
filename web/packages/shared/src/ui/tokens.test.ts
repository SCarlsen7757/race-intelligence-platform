import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { contrast, difference } from '../testing/colour';

const stylesheet = readFileSync(resolve(__dirname, 'tokens.css'), 'utf8');
const colours = new Map(
  [...stylesheet.matchAll(/--([\w-]+): (#\w{6});/g)].map((match) => [match[1]!, match[2]!]),
);

function token(name: string): string {
  const colour = colours.get(name);
  if (colour === undefined) {
    throw new Error(`tokens.css has no colour called --${name}.`);
  }

  return colour;
}

describe('the palette', () => {
  const classes = ['class-1', 'class-2', 'class-3', 'class-4'];

  it.each(['ink', 'muted', 'reference', 'lost', 'won', 'best', 'error', ...classes])(
    'can be read as text: %s',
    (name) => {
      expect(contrast(token(name), token('ground'))).toBeGreaterThanOrEqual(4.5);
    },
  );

  it.each(['ink', 'muted'])('can be read as text on a hovered row: %s', (name) => {
    expect(contrast(token(name), token('surface'))).toBeGreaterThanOrEqual(4.5);
  });

  // The word is written on the flag itself.
  it.each(['flag-yellow', 'flag-green'])('can be written on: %s', (name) => {
    expect(contrast(token(name), token('ground'))).toBeGreaterThanOrEqual(7);
  });

  // Each class also has a shape, so this only has to tell them apart at a glance.
  it('keeps the classes apart', () => {
    for (const one of classes) {
      for (const other of classes.filter((name) => name !== one)) {
        expect(difference(token(one), token(other), 'normal')).toBeGreaterThan(15);
        expect(difference(token(one), token(other), 'deutan')).toBeGreaterThan(8);
        expect(difference(token(one), token(other), 'protan')).toBeGreaterThan(8);
      }
    }
  });

  // They are on the same screen, and purple means the best lap wherever it is.
  it.each(classes)('keeps %s apart from the colours that mean something else', (name) => {
    for (const other of ['lost', 'won', 'best']) {
      expect(difference(token(name), token(other), 'normal'), other).toBeGreaterThan(12);
    }
  });

  // Time lost and time won share one plot, and nothing but the side of zero backs the colour up.
  it.each(['normal', 'protan', 'deutan'] as const)(
    'keeps lost and won apart with %s vision',
    (vision) => {
      expect(difference(token('lost'), token('won'), vision)).toBeGreaterThan(15);
    },
  );
});
