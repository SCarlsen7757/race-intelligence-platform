import { act, fireEvent, screen } from '@testing-library/react';
import { stubFetch, type FetchStub } from '@race-intelligence/shared/testing/stubFetch.ts';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { FakeWebSocket, socket } from './testing/fakeWebSocket';
import { renderApp } from './testing/renderApp';

let reads: FetchStub;

beforeEach(() => {
  FakeWebSocket.instances = [];
  vi.stubGlobal('WebSocket', FakeWebSocket);
  reads = stubFetch({ '/api/v1/sessions': { body: { sessions: [] } } });
});

afterEach(() => {
  vi.unstubAllGlobals();
  reads.restore();
});

const go = (path: string, push: (path: string) => void) => act(async () => push(path));
const focused = () => document.activeElement?.textContent;

// One test, because it is about the first page that a browser opens, and that comes only once.
it('gives every page a title, and the keyboard goes on from its heading', async () => {
  const { router } = await renderApp('/');
  const push = (path: string) => router.history.push(path);
  expect(document.title).toBe('Sessions | Race Intelligence');
  // The browser knows best where to begin.
  expect(document.activeElement).toBe(document.body);

  await go('/guide', push);
  expect(document.title).toBe('Start here, Guide | Race Intelligence');
  expect(focused()).toBe('Guide');
  await go('/guide/live', push);
  expect(document.title).toBe('Watch a session live, Guide | Race Intelligence');
  expect(focused()).toBe('Watch a session live');

  await go('/rooms/room', push);
  expect(document.title).toBe('Session | Race Intelligence');
  await act(async () =>
    socket().deliver({
      type: 'roomList',
      rooms: [
        {
          roomId: 'room',
          gameKey: 'raceroom',
          trackName: 'Spa',
          layoutName: 'Grand Prix',
          sessionType: 2,
          driverCount: 1,
          isReplay: false,
          recordingIds: [],
          publishers: [],
          lastUpdatedAtUtc: '2026-01-01T12:00:00Z',
        },
      ],
    }),
  );
  expect(document.title).toBe('Spa, Grand Prix, Race, live | Race Intelligence');
  expect(focused()).toBe('Spa, Grand Prix');

  // Another tab is the same page.
  const tab = screen.getByRole('link', { name: 'Car' });
  act(() => (document.activeElement as HTMLElement).blur());
  await act(async () => fireEvent.click(tab));
  expect(tab.getAttribute('aria-current')).toBe('page');
  expect(document.activeElement).toBe(document.body);

  fireEvent.click(screen.getByRole('button', { name: 'Skip to the content' }));
  expect(document.activeElement).toBe(screen.getByRole('main'));

  await go('/sessions/019b0000-0000-7000-8000-000000000000', push);
  expect(document.title).toBe('The session could not be shown | Race Intelligence');
  expect(focused()).toBe('The session could not be shown');
  await go('/nowhere', push);
  expect(document.title).toBe('Page not found | Race Intelligence');
  expect(focused()).toBe('Page not found');
  expect(document.querySelectorAll('head title')).toHaveLength(1);
});
