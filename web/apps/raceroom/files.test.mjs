import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterAll, describe, expect, it } from 'vitest';
import { files } from './files.mjs';

const dir = mkdtempSync(join(tmpdir(), 'files'));
mkdirSync(join(dir, 'assets'));
writeFileSync(join(dir, 'assets', 'app-1a2b.js'), 'a script');
afterAll(() => rmSync(dir, { recursive: true }));

const next = () => new Response('the page');
const ask = async (middleware, path) =>
  middleware(new Request(`http://race.example.com${path}`), next);

describe('files', () => {
  it('are below the place of the dashboard, and kept for a year', async () => {
    const answer = await ask(files('/game/', dir), '/game/assets/app-1a2b.js');

    expect(await answer.text()).toBe('a script');
    expect(answer.headers.get('cache-control')).toContain('max-age=31536000');
  });

  it.each([
    '/assets/app-1a2b.js',
    '/game/assets/other.js',
    '/game/',
    '/game',
    '/games/assets/app-1a2b.js',
  ])('leaves %s to the pages', async (path) => {
    expect(await (await ask(files('/game/', dir), path)).text()).toBe('the page');
  });
});
