import { mkdtempSync, renameSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { runInNewContext } from 'node:vm';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { CAR_CLASSES } from './app/names.gen.ts';
import { configScript, parseSettings, settingsReader } from './settings.ts';

const USUAL = join(import.meta.dirname, 'dashboard.json');
const fileOf = (carClasses: unknown) => JSON.stringify({ carClasses });

describe('the settings', () => {
  it('are names of RaceRoom, which only have to be spelled right', () => {
    expect(
      parseSettings(`\uFEFF${fileOf({ GT3: ['DTM 2025', ' gtr 3 '], Touring: ['WTCR 2018'] })}`),
    ).toEqual({
      settings: {
        carClasses: [
          { name: 'GT3', ids: ['1703', '13136'] },
          { name: 'Touring', ids: [expect.stringMatching(/^\d+$/)] },
        ],
      },
      problems: [],
    });
    // Else one of them could never be chosen.
    expect(new Set([...CAR_CLASSES.values()].map((name) => name.trim().toLowerCase())).size).toBe(
      CAR_CLASSES.size,
    );
  });

  it('leave out what cannot be used, and say so', () => {
    const { settings, problems } = parseSettings(
      fileOf({ GT3: ['GTR 3', 'GT3', 7, 'GTR 3'], DTM: ['GTR 3', 'DTM 2025'], None: [] }),
    );

    expect(settings.carClasses).toEqual([
      { name: 'GT3', ids: ['1703'] },
      { name: 'DTM', ids: ['13136'] },
    ]);
    expect(problems).toEqual([
      'RaceRoom has no class "GT3"',
      'RaceRoom has no class 7',
      '"GTR 3" is in "GT3" already',
      '"GTR 3" is in "GT3" already',
    ]);
  });

  it.each(['', '{', '[]', 'null', '{}', fileOf([]), fileOf({ GT3: 'GTR 3' })])(
    'are not in a file like %j',
    (text) => {
      expect(() => parseSettings(text)).toThrow();
    },
  );
});

describe('reading them', () => {
  let folder: string;
  let own: string;
  let log: string[];
  let read: () => readonly { name: string; ids: readonly string[] }[];

  beforeEach(() => {
    folder = mkdtempSync(join(tmpdir(), 'settings-'));
    own = join(folder, 'dashboard.json');
    log = [];
    const reader = settingsReader(own, USUAL, (message) => log.push(message));
    read = () => reader().carClasses;
  });

  afterEach(() => rmSync(folder, { recursive: true }));

  it('gives the usual ones for as long as there are no others', () => {
    // All cars with the same rules, by RaceRoom's own list.
    expect(read()).toMatchObject([{ name: 'GT3', ids: { length: 15 } }]);
    expect(parseSettings(fileOf({ GT3: [] })).problems).toEqual([]);

    writeFileSync(own, fileOf({}));
    expect(read()).toEqual([]);
    rmSync(own);
    expect(read()).toHaveLength(1);
    expect(log).toHaveLength(3);
  });

  it('notices a change, also when the file is another one with the same name', () => {
    writeFileSync(own, fileOf({ A: ['GTR 3'] }));
    expect(read()).toEqual([{ name: 'A', ids: ['1703'] }]);
    writeFileSync(join(folder, 'new'), fileOf({ B: ['GTR 3', 'GTR 33'] }));
    renameSync(join(folder, 'new'), own);
    expect(read()).toEqual([{ name: 'B', ids: ['1703'] }]);
    expect(read()).toHaveLength(1);

    // Once for each change, and not for each page.
    expect(log).toEqual([
      expect.stringContaining('A (1)'),
      expect.stringContaining('B (1)\nsettings: RaceRoom has no class "GTR 33"'),
    ]);
  });

  it('keeps those from before when the file is broken', () => {
    writeFileSync(own, '{');
    expect(read()).toMatchObject([{ name: 'GT3' }]);
    writeFileSync(own, fileOf({ A: ['GTR 3'] }));
    read();
    writeFileSync(own, '{');
    expect(read()).toEqual([{ name: 'A', ids: ['1703'] }]);
    read();
    expect(log).toHaveLength(3);
    expect(log[2]).toContain('cannot be used');
  });
});

it('reaches the page whatever a class is called', () => {
  const config = { replays: true, carClasses: [{ name: '</script><!--<script>$&"', ids: ['1'] }] };
  const script = configScript(config);
  expect(script).not.toContain('<');

  const window: { __RIP_CONFIG__?: unknown } = {};
  runInNewContext(script, { window });
  expect(window.__RIP_CONFIG__).toEqual(config);
});
