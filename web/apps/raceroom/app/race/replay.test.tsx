import type { LiveViewMessage, TowerRow } from '@race-intelligence/shared/live/contracts.ts';
import type { ReplayStatus } from '@race-intelligence/shared/replay/client.ts';
import { act, fireEvent, screen } from '@testing-library/react';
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
  drivers: [
    { entryNumber: 3, driverKey: 'ada' },
    { entryNumber: 7, driverKey: 'bo' },
    { entryNumber: 9, driverKey: 'cy' },
  ],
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
    recordingIds: [],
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

  it('begins with the driver in the address, and leads back to whom is shown', async () => {
    const car = (driverKey: string, displayName: string, tier: TowerRow['tier']): TowerRow => ({
      driverKey,
      displayName,
      isComputer: false,
      tier,
      completedLaps: 3,
      currentSectorMs: [],
      previousSectorMs: [],
      bestSectorMs: [],
      pitStopStatus: -1,
      finishStatus: 0,
    });
    await renderApp(`/rooms/${ROOM}?driver=7`);
    await deliver(rooms(ROOM));
    const see = (...drivers: TowerRow[]) =>
      deliver({
        type: 'towerSnapshot',
        roomId: ROOM,
        capturedAtUtc: '2026-01-01T12:00:00Z',
        sessionSeconds: 0,
        ageSeconds: 0,
        drivers,
      });
    const ada = car('ada', 'Ada Ash', 'Self');
    const cy = car('cy', 'Cy Cole', 'Observed');
    await see(ada, cy);
    const laps = () => screen.getByRole('link', { name: 'Laps' }).getAttribute('href');

    const picker = screen.getByRole<HTMLSelectElement>('combobox', { name: 'Driver' });
    expect(picker.value).toBe('ada');

    // The wanted driver joined later.
    const bo = car('bo', 'Bo Birk', 'Self');
    await see(ada, bo, cy);
    expect(picker.value).toBe('bo');
    expect(laps()).toBe(`/sessions/${SESSION}?tab=laps&driver=7`);

    await act(async () => fireEvent.change(picker, { target: { value: 'cy' } }));
    await see(ada, bo, cy);
    expect(laps()).toBe(`/sessions/${SESSION}?tab=laps&driver=9`);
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
      `/sessions/${SESSION}?tab=laps`,
    );
  });
});
