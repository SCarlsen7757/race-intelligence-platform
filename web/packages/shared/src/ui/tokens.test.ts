import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { contrast, difference } from '../testing/colour';

const stylesheet = readFileSync(resolve(__dirname, 'tokens.css'), 'utf8');
const pairs = new Map(
  [...stylesheet.matchAll(/--([\w-]+): light-dark\((#\w{6}), (#\w{6})\);/g)].map((match) => [
    match[1]!,
    { light: match[2]!, dark: match[3]! },
  ]),
);

function token(name: string, theme: 'light' | 'dark'): string {
  const pair = pairs.get(name);
  if (pair === undefined) {
    throw new Error(`tokens.css has no colour called --${name}.`);
  }

  return pair[theme];
}

describe.each(['light', 'dark'] as const)('the %s palette', (theme) => {
  it.each(['ink', 'muted', 'reference', 'lost', 'won', 'best', 'error'])(
    'can be read as text: %s',
    (name) => {
      expect(contrast(token(name, theme), token('ground', theme))).toBeGreaterThanOrEqual(4.5);
    },
  );

  it.each(['ink', 'muted'])('can be read as text on a hovered row: %s', (name) => {
    expect(contrast(token(name, theme), token('surface', theme))).toBeGreaterThanOrEqual(4.5);
  });

  // Time lost and time won share one plot, and nothing but the side of zero backs the colour up.
  it.each(['normal', 'protan', 'deutan'] as const)(
    'keeps lost and won apart with %s vision',
    (vision) => {
      expect(difference(token('lost', theme), token('won', theme), vision)).toBeGreaterThan(15);
    },
  );
});
