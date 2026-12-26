/**
 * Writes `app/carClasses.gen.ts` from RaceRoom's own list of cars and tracks. The game only sends the number of a
 * class, and the live view has no database to look it up in. A test fails when the file is out of date.
 *
 *   npm run classes
 */
import { readFileSync, writeFileSync } from 'node:fs';

const list = new URL(
  '../../../../src/RaceIntelligence.Ingest.RaceRoom/r3e-data.json',
  import.meta.url,
);
const output = new URL('../app/carClasses.gen.ts', import.meta.url);

/** @param {string} json RaceRoom's list. */
export const carClasses = (json) =>
  [
    '// Written by scripts/generate-car-classes.mjs. Do not change it here.',
    '',
    '/** What RaceRoom calls each class of cars, by its id. */',
    'export const CAR_CLASSES: Readonly<Record<string, string>> = {',
    ...Object.values(JSON.parse(json).classes).map(
      ({ Id, Name }) => `  ${Id}: '${Name.trim().replaceAll(/['\\]/g, '\\$&')}',`,
    ),
    '};',
    '',
  ].join('\n');

if (process.argv[1]?.endsWith('generate-car-classes.mjs')) {
  writeFileSync(output, carClasses(readFileSync(list, 'utf8')));
}
