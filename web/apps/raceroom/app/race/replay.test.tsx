import type { LiveViewMessage } from '@race-intelligence/shared/live/contracts.ts';
import type { ReplayStatus } from '@race-intelligence/shared/replay/client.ts';
import { act, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FakeWebSocket, socket } from '../testing/fakeWebSocket';
import { renderApp } from '../testing/renderApp';

const ID = '0198b1f0-0000-7000-8000-00000000000a';
const PATH = `/replays/${ID.replaceAll('-', '')}`;
const ROOM = `replay-${ID.replaceAll('-', '')}`;
const SESSION = '0198b1f0-0000-7000-8000-00000000000b';

const status = (more: Partial<ReplayStatus> = {}): ReplayStatus => ({
  replayId: ID,
  sessionId: SESSION,
  state: 'Playing',
  speed: 1,
  positionSeconds: 245,
  durationSeconds: 3845,
  ...more,
});

const rooms = (...ids: string[]): LiveViewMessage => ({
  type: 'roomList',
  rooms: ids.map((roomId) => ({
    roomId,
    gameKey: 'raceroom',
    trackName: 'Spa',
    layoutName: 'Grand Prix',
    sessionType: 0,
    driverCount: 1,
    isReplay: true,
    publishers: [],
    lastUpdatedAtUtc: '2026-01-01T12:00:00Z',
  })),
});

/** The service, which answers with what it was told to be. */
let playing: ReplayStatus;
let requests: { method: string; path: string; body: unknown }[];

const deliver = (message: LiveViewMessage) => act(async () => socket().deliver(message));
const pass = (ms: number) => act(async () => vi.advanceTimersByTimeAsync(ms));
const press = (name: string) =>
  act(async () => screen.getByRole<HTMLButtonElement>('button', { name }).click());

describe('a replay', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
    FakeWebSocket.instances = [];
    playing = status();
    requests = [];
    vi.stubGlobal('WebSocket', FakeWebSocket);
    vi.stubGlobal('fetch', (path: string, { method = 'GET', body }: RequestInit = {}) => {
      const sent = body === undefined ? null : (JSON.parse(body as string) as object);
      requests.push({ method, path, body: sent });
      if (sent !== null && 'paused' in sent) {
        playing = status({ state: sent.paused === true ? 'Paused' : 'Playing' });
      } else if (sent !== null && 'speed' in sent) {
        playing = status({ speed: sent.speed as number });
      }

      return Promise.resolve(Response.json(playing));
    });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('can be paused and sped up, and keeps telling that somebody is watching', async () => {
    await renderApp(`/rooms/${ROOM}`);
    await deliver(rooms(ROOM));

    expect(screen.getByText('4:05 of 1:04:05')).toBeDefined();
    expect(screen.getByRole('button', { name: '1×', pressed: true })).toBeDefined();

    await press('4×');
    expect(requests.at(-1)).toEqual({
      method: 'PATCH',
      path: PATH,
      body: { speed: 4 },
    });
    expect(screen.getByRole('button', { name: '4×', pressed: true })).toBeDefined();

    await press('Pause');
    expect(screen.getByText('Practice, replay paused')).toBeDefined();
    expect(screen.getByRole('button', { name: 'Play' })).toBeDefined();

    // Somebody else starts it again.
    playing = status();
    await pass(2100);
    expect(screen.getByText('Practice, replay')).toBeDefined();
  });

  it('also counts as watched from the pit wall', async () => {
    await renderApp(`/rooms/${ROOM}/wall`);
    await deliver(rooms(ROOM));
    requests = [];
    await pass(2100);

    expect(requests.filter(({ path }) => path === PATH)).not.toHaveLength(0);
  });

  it('says when it has ended, and leads back to the laps', async () => {
    await renderApp(`/rooms/${ROOM}`);
    await deliver(rooms(ROOM));
    playing = status({ state: 'Ended' });
    await pass(2100);

    expect(screen.getByText('Replay ended')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Pause' })).toBeNull();
    await deliver(rooms());
    expect(screen.getByRole('link', { name: 'Laps' }).getAttribute('href')).toBe(
      `/sessions/${SESSION}`,
    );
  });
});
