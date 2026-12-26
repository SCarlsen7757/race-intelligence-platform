import { afterEach, describe, expect, it, vi } from 'vitest';
import { DEFAULT_READ_URL } from './readUrlBuild';
import { fetchLapsTelemetry, fetchSession, fetchSessions, ReadApiError } from './client';
import { stubFetch, type FetchStub } from '../testing/stubFetch';

const CHANNELS = ['throttle', 'brake'];

describe('the read API client', () => {
  let stub: FetchStub | null = null;

  afterEach(() => {
    stub?.restore();
    stub = null;
  });

  it('reads a page of sessions from the read origin, not the hub', async () => {
    stub = stubFetch({ '/api/v1/sessions': { body: { sessions: [], nextBefore: null } } });

    await fetchSessions();

    // The two origins are genuinely different services; a history fetch aimed at the hub gets a 404.
    expect(stub.requested).toEqual(['/api/v1/sessions']);
  });

  it('can ask for one layout only', async () => {
    stub = stubFetch({ '/api/v1/sessions?limit=5&layoutId=xyz': { body: { sessions: [] } } });

    await fetchSessions({ limit: 5, layoutId: 'xyz' });

    expect(stub.requested).toEqual(['/api/v1/sessions?limit=5&layoutId=xyz']);
  });

  it('sends limit and before only when asked for them', async () => {
    stub = stubFetch({
      '/api/v1/sessions': { body: { sessions: [] } },
      '/api/v1/sessions?limit=5': { body: { sessions: [] } },
      '/api/v1/sessions?limit=5&before=2026-01-01T00%3A00%3A00Z': { body: { sessions: [] } },
    });

    await fetchSessions();
    await fetchSessions({ limit: 5 });
    await fetchSessions({ limit: 5, before: '2026-01-01T00:00:00Z' });

    expect(stub.requested).toEqual([
      '/api/v1/sessions',
      '/api/v1/sessions?limit=5',
      '/api/v1/sessions?limit=5&before=2026-01-01T00%3A00%3A00Z',
    ]);
  });

  it('continues a session page using both the timestamp and the id', async () => {
    const nextBefore = '2026-01-01T00:00:00Z';
    const nextBeforeId = 'c0464afc-e74c-458c-b003-2a159bdb7390';
    const next = '/api/v1/sessions?before=2026-01-01T00%3A00%3A00Z&beforeId=' + nextBeforeId;
    stub = stubFetch({
      '/api/v1/sessions': { body: { sessions: [], nextBefore, nextBeforeId } },
      [next]: { body: { sessions: [] } },
    });

    const page = await fetchSessions();
    if (!page.nextBefore || !page.nextBeforeId) throw new Error('Missing continuation cursor');
    await fetchSessions({ before: page.nextBefore, beforeId: page.nextBeforeId });

    expect(stub.requested).toEqual(['/api/v1/sessions', next]);
  });

  it('can be cancelled', async () => {
    const controller = new AbortController();
    controller.abort();
    const request = vi.spyOn(globalThis, 'fetch').mockImplementation(async (_, init) => {
      init?.signal?.throwIfAborted();
      throw new Error('Missing cancellation');
    });
    try {
      await expect(
        fetchLapsTelemetry('abc', [3], CHANNELS, controller.signal),
      ).rejects.toMatchObject({
        name: 'AbortError',
      });
    } finally {
      request.mockRestore();
    }
  });

  it('gives up when there is no answer', async () => {
    const minute = new AbortController();
    const timeout = vi.spyOn(AbortSignal, 'timeout').mockReturnValue(minute.signal);
    const request = vi.spyOn(globalThis, 'fetch').mockImplementation(
      (_, init) =>
        new Promise((_resolve, reject) => {
          init!.signal!.addEventListener('abort', () => reject(new Error('No answer')));
        }),
    );
    try {
      const answer = fetchLapsTelemetry('abc', [3], CHANNELS, new AbortController().signal);
      minute.abort();
      await expect(answer).rejects.toThrow('No answer');
    } finally {
      request.mockRestore();
      timeout.mockRestore();
    }
  });

  it('spells several laps as one comma-separated request', async () => {
    stub = stubFetch({
      '/api/v1/recordings/abc/telemetry?lap=3,5&channels=throttle,brake': {
        body: {
          recordingId: 'abc',
          laps: [
            { lapNumber: 3, sampleCount: 0, channels: {} },
            { lapNumber: 5, sampleCount: 0, channels: {} },
          ],
        },
      },
    });

    // One round trip, so an overlay cannot have its laps arrive out of step.
    const telemetry = await fetchLapsTelemetry('abc', [3, 5], CHANNELS);

    expect(stub.requested).toEqual([
      '/api/v1/recordings/abc/telemetry?lap=3,5&channels=throttle,brake',
    ]);
    expect(telemetry.laps.map((lap) => lap.lapNumber)).toEqual([3, 5]);
  });

  it('surfaces the problem detail rather than a generic failure', async () => {
    stub = stubFetch({
      '/api/v1/recordings/abc/telemetry?lap=3&channels=throttle,brake': {
        status: 400,
        body: {
          detail: 'Lap 3 holds 41000 samples; this endpoint serves at most 36000 for one lap.',
        },
      },
    });

    // The server writes these to be shown. Replacing them with "request failed" throws away the
    // only sentence that explains what to do next.
    await expect(fetchLapsTelemetry('abc', [3], CHANNELS)).rejects.toThrow(/41000 samples/);
  });

  it('marks a 404 so a caller can tell "no such session" from "service down"', async () => {
    stub = stubFetch({
      '/api/v1/sessions/missing': { status: 404, body: { detail: 'No session.' } },
    });

    // The two produce very different things to put on screen, so the distinction has to survive
    // the throw rather than being recovered from the message.
    const error = await fetchSession('missing').catch((cause: unknown) => cause);

    expect(error).toBeInstanceOf(ReadApiError);
    expect((error as ReadApiError).isNotFound).toBe(true);
    expect((error as ReadApiError).status).toBe(404);
  });

  it('does not mark a 503 as not-found', async () => {
    stub = stubFetch({ '/api/v1/sessions/abc': { status: 503, body: { detail: 'Down.' } } });

    const error = await fetchSession('abc').catch((cause: unknown) => cause);

    expect((error as ReadApiError).isNotFound).toBe(false);
  });

  it('falls back to a status message when the error body is not a problem document', async () => {
    stub = stubFetch({ '/api/v1/sessions': { status: 503, body: 'nope' } });

    await expect(fetchSessions()).rejects.toThrow(/status 503/);
  });

  it('builds URLs against the default read origin under test', () => {
    // Pinned in vitest.config.ts so this assertion does not answer differently on a machine that
    // happens to have READ_URL exported.
    expect(DEFAULT_READ_URL).toBe('http://localhost:5049');
  });
});
