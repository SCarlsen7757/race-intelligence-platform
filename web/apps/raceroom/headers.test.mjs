import { describe, expect, it } from 'vitest';
import { contentPolicy, secure } from './headers.mjs';

describe('headers', () => {
  it('are on every answer, and leave what is there already', async () => {
    const answer = await secure(null, () =>
      Promise.resolve(new Response('a', { status: 404, headers: { etag: '"1"' } })),
    );

    expect(answer.status).toBe(404);
    expect(await answer.text()).toBe('a');
    expect(answer.headers.get('etag')).toBe('"1"');
    expect(answer.headers.get('x-frame-options')).toBe('DENY');
    expect(answer.headers.get('x-content-type-options')).toBe('nosniff');
  });

  it('allow the hub as a socket too, encrypted when the page is', () => {
    const policy = (hubUrl) => contentPolicy({ hubUrl, readUrl: 'http://read:1' })('abc');

    expect(policy('https://race.example.com')).toContain(
      "connect-src 'self' https://race.example.com wss://race.example.com http://read:1",
    );
    expect(policy('http://race:5044')).toContain('http://race:5044 ws://race:5044 ');
    expect(policy('http://race:5044')).toContain("script-src 'self' 'nonce-abc'");
  });
});
