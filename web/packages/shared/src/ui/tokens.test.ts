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
  it.each(['ink', 'muted', 'reference', 'lost', 'won', 'best', 'error'])(
    'can be read as text: %s',
    (name) => {
      expect(contrast(token(name), token('ground'))).toBeGreaterThanOrEqual(4.5);
    },
  );

  it.each(['ink', 'muted'])('can be read as text on a hovered row: %s', (name) => {
    expect(contrast(token(name), token('surface'))).toBeGreaterThanOrEqual(4.5);
  });

  // Time lost and time won share one plot, and nothing but the side of zero backs the colour up.
  it.each(['normal', 'protan', 'deutan'] as const)(
    'keeps lost and won apart with %s vision',
    (vision) => {
      expect(difference(token('lost'), token('won'), vision)).toBeGreaterThan(15);
    },
  );
});
