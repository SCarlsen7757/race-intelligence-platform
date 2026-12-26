import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { expect, it } from 'vitest';
import { carClasses } from './generate-car-classes.mjs';

const read = (path) =>
  readFileSync(resolve(import.meta.dirname, path), 'utf8').replaceAll('\r', '');

it('has written the classes of the newest list. If not, run npm run classes', () => {
  expect(read('../app/carClasses.gen.ts')).toBe(
    carClasses(read('../../../../src/RaceIntelligence.Ingest.RaceRoom/r3e-data.json')),
  );
});
