import { afterEach, expect, it, vi } from 'vitest';
import { readReplay } from '../replay/client';
import { here } from './here';

afterEach(() => {
  vi.unstubAllEnvs();
  vi.unstubAllGlobals();
});

it('is below the place of the app, also for what is asked of the server', async () => {
  vi.stubEnv('BASE_URL', '/game/');
  const fetch = vi.fn(() => Promise.resolve(Response.json({})));
  vi.stubGlobal('fetch', fetch);

  await readReplay('1');

  expect(here('guide/start')).toBe('/game/guide/start');
  expect(fetch).toHaveBeenCalledWith('/game/replays/1', undefined);
});
