import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';
import { names } from './generate-names.mjs';

const read = (path) =>
  readFileSync(resolve(import.meta.dirname, path), 'utf8').replaceAll('\r', '');

it('has written the names of the newest list. If not, run npm run names', () => {
  expect(read('../app/names.gen.ts')).toBe(
    names(read('../../../../src/RaceIntelligence.Ingest.RaceRoom/r3e-data.json')),
  );
});
