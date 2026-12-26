import { describe, expect, it, vi } from 'vitest';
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

  it('are on the answer when there is no page either', async () => {
    const log = vi.spyOn(console, 'error').mockImplementation(() => {});
    const answer = await secure(null, () => {
      throw new Error('broken');
    });
    log.mockRestore();

    expect(answer.status).toBe(500);
    expect(await answer.text()).not.toContain('broken');
    expect(answer.headers.get('x-frame-options')).toBe('DENY');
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
