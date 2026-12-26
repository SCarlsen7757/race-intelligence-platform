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

  it('let a page talk to its own address only, and run the scripts with its nonce', () => {
    expect(contentPolicy('abc')).toContain("connect-src 'self';");
    expect(contentPolicy('abc')).toContain("script-src 'self' 'nonce-abc'");
  });

  it('allow the pictures of RaceRoom, and do not tell its site which page they are on', async () => {
    expect(contentPolicy('abc')).toContain(
      "img-src 'self' https://game.raceroom.com https://game.raceroomracing.com;",
    );
    const answer = await secure(null, () => Promise.resolve(new Response('a')));
    expect(answer.headers.get('referrer-policy')).toBe('same-origin');
  });
});
