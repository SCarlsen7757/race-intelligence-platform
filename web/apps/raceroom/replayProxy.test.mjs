import { afterEach, describe, expect, it, vi } from 'vitest';
import { replayProxy } from './replayProxy.mjs';

const ID = '0198b1f0-0000-7000-8000-000000000001';
const proxy = replayProxy('/raceroom/', 'http://replay:8080');
const next = () => new Response('the page');

/** As the server gets it, which is without the limits that a browser sets for a page. */
const request = (method, path, headers = {}) => ({
  method,
  url: `http://race.example.com${path}`,
  headers: new Headers({ host: 'race.example.com', ...headers }),
  text: () => Promise.resolve('{"paused":true}'),
});

const own = { origin: 'https://race.example.com', 'content-length': '15' };

describe('replayProxy', () => {
  afterEach(() => vi.unstubAllGlobals());

  const service = () => {
    const fetch = vi.fn(() => Promise.resolve(Response.json({ state: 'Paused' })));
    vi.stubGlobal('fetch', fetch);
    return fetch;
  };

  it('passes reads and changes on to the service', async () => {
    const fetch = service();

    expect(await (await proxy(request('GET', `/raceroom/replays/${ID}`), next)).json()).toEqual({
      state: 'Paused',
    });
    await proxy(request('PATCH', `/raceroom/replays/${ID}`, own), next);
    await proxy(request('POST', '/raceroom/replays', own), next);

    expect(fetch.mock.calls.map(([url, { method, body }]) => [url.href, method, body])).toEqual([
      [`http://replay:8080/api/replays/${ID}`, 'GET', undefined],
      [`http://replay:8080/api/replays/${ID}`, 'PATCH', '{"paused":true}'],
      ['http://replay:8080/api/replays', 'POST', '{"paused":true}'],
    ]);
  });

  it.each([
    ['another site', 'POST', { ...own, origin: 'https://evil.example.com' }, 403],
    ['no origin', 'PATCH', { 'content-length': '15' }, 403],
    ['a sandboxed page', 'POST', { ...own, origin: 'null' }, 403],
    ['a long body', 'POST', { ...own, 'content-length': '5000' }, 413],
    ['another method', 'DELETE', own, 405],
  ])('refuses %s', async (_, method, headers, status) => {
    const fetch = service();

    expect((await proxy(request(method, '/raceroom/replays', headers), next)).status).toBe(status);
    expect(fetch).not.toHaveBeenCalled();
  });

  it.each([
    '/',
    '/raceroom/replays/../health',
    '/raceroom/replays/x',
    '/raceroom/replaysx',
    '/rooms/1',
  ])('leaves %s to the pages', async (path) => {
    const fetch = service();

    expect(await (await proxy(request('GET', path), next)).text()).toBe('the page');
    expect(fetch).not.toHaveBeenCalled();
  });

  it('says so when the service does not answer', async () => {
    vi.stubGlobal('fetch', () => Promise.reject(new TypeError('fetch failed')));

    expect((await proxy(request('GET', `/raceroom/replays/${ID}`), next)).status).toBe(502);
  });
});
