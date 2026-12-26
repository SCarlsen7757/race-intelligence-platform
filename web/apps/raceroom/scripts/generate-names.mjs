/**
 * Writes `app/names.gen.ts` from RaceRoom's own list of cars and tracks. The game only sends the number of a class
 * and of a maker, and the live view has no database to look them up in. A test fails when the file is out of date.
 *
 *   npm run names
 */
import { readFileSync, writeFileSync } from 'node:fs';

const list = new URL(
  '../../../../src/RaceIntelligence.Ingest.RaceRoom/r3e-data.json',
  import.meta.url,
);
const output = new URL('../app/names.gen.ts', import.meta.url);

/** @param {string} json RaceRoom's list. */
export const names = (json) => {
  const { classes, manufacturers } = JSON.parse(json);

  return [
    '// Written by scripts/generate-names.mjs. Do not change it here.',
    '',
    ...namesOf('What RaceRoom calls each class of cars, by its id.', 'CAR_CLASSES', classes),
    ...namesOf("Who makes the cars, by RaceRoom's id.", 'MANUFACTURERS', manufacturers),
  ].join('\n');
};

const namesOf = (about, constant, list) => [
  `/** ${about} */`,
  `export const ${constant}: ReadonlyMap<string, string> = new Map([`,
  ...Object.values(list).map(
    ({ Id, Name }) => `  ['${Id}', '${Name.trim().replaceAll(/['\\]/g, '\\$&')}'],`,
  ),
  ']);',
  '',
];

if (process.argv[1]?.endsWith('generate-names.mjs')) {
  writeFileSync(output, names(readFileSync(list, 'utf8')));
}
