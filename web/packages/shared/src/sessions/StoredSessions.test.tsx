import {
  createMemoryHistory,
  createRootRoute,
  createRouter,
  RouterProvider,
} from '@tanstack/react-router';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import type { StoredRecording, StoredSession } from '../history/contracts';
import { SimBaseContext } from '../sim/sim';
import { stubFetch, type FetchStub, type StubRoutes } from '../testing/stubFetch';
import { testSim } from '../testing/testSim';
import { StoredSessions } from './StoredSessions';

let stub: FetchStub | null = null;

afterEach(() => {
  stub?.restore();
  stub = null;
});

// A router, because every row holds a `Link`. Nothing here navigates.
async function renderRoutes(routes: StubRoutes) {
  stub = stubFetch(routes);
  const router = createRouter({
    routeTree: createRootRoute({
      component: () => (
        <SimBaseContext value={testSim()}>
          <StoredSessions />
        </SimBaseContext>
      ),
    }),
    history: createMemoryHistory({ initialEntries: ['/'] }),
  });

  await router.load();
  render(<RouterProvider router={router} />);
}

const renderSessions = (...sessions: StoredSession[]) =>
  renderRoutes({ '/api/v1/sessions': { body: { sessions } } });

// Overrides allow an explicit `undefined`, which `Partial` does not under
// `exactOptionalPropertyTypes`. "This session has no track name" is what several tests are about.
type Overrides<T> = { [K in keyof T]?: T[K] | undefined };

const recording = (overrides: Overrides<StoredRecording> = {}) =>
  ({
    recordingId: '11111111-1111-1111-1111-111111111111',
    entryNumber: 0,
    startedAtUtc: '2026-08-24T12:00:00Z',
    carName: 'Test GT3 Car',
    driverId: 'ayrton',
    driverName: 'Ayrton',
    driverMismatch: false,
    lapCount: 12,
    bestLapMs: 91_734,
    hasTelemetry: true,
    ...overrides,
  }) as StoredRecording;

/** With one recording, unless there are others. */
const session = (
  own: Overrides<StoredRecording> = {},
  overrides: Overrides<StoredSession> = {},
): StoredSession =>
  ({
    sessionId: own.recordingId ?? '11111111-1111-1111-1111-111111111111',
    startedAtUtc: own.startedAtUtc ?? '2026-08-24T12:00:00Z',
    trackName: 'Suzuka',
    layoutName: 'Grand Prix',
    sessionType: 1,
    recordings: [recording(own)],
    ...overrides,
  }) as StoredSession;

describe('StoredSessions', () => {
  it('says so when there is nothing stored', async () => {
    await renderSessions();

    expect(await screen.findByText('None')).toBeDefined();
  });

  it('shows what was driven, by whom, and the best valid lap', async () => {
    await renderSessions(session());

    const row = (await screen.findByText('Suzuka, Grand Prix')).closest('tr')!;
    expect(row.textContent).toContain('Test GT3 Car');
    expect(row.textContent).toContain('Ayrton');
    expect(row.textContent).toContain('12 laps');
    expect(row.textContent).toContain('1:31.734');
  });

  it('has one row for everybody who was in it, with who was the fastest', async () => {
    const bo = { driverName: 'Bo', entryNumber: 4, carName: 'Test GT4 Car' };
    await renderSessions(
      session(
        {},
        {
          recordings: [
            recording(),
            recording({ ...bo, recordingId: 'b', lapCount: 6, bestLapMs: 90_500 }),
            // Bo left and came back.
            recording({
              ...bo,
              recordingId: 'c',
              lapCount: 7,
              bestLapMs: 90_900,
              driverMismatch: true,
            }),
          ],
        },
      ),
    );

    const row = (await screen.findByText('Suzuka, Grand Prix')).closest('tr')!;
    expect([...row.cells].slice(3).map((cell) => cell.textContent)).toEqual([
      'Test GT3 Car, Test GT4 Car',
      'Ayrton, Bo (account not linked to the uploader)',
      '13 laps',
      'Bo 1:30.500',
    ]);
  });

  it('is not without a finished lap when one of them has one', async () => {
    const recordings = [
      recording({ lapCount: 0, bestLapMs: undefined }),
      recording({ recordingId: 'b', entryNumber: 1 }),
    ];
    await renderSessions(session({}, { recordings }));

    expect(await screen.findByText('12')).toBeDefined();
    expect(screen.queryByText(/without a finished lap/)).toBeNull();
  });

  it('names a layout once', async () => {
    await renderSessions(session({}, { trackName: 'Brands Hatch Grand Prix' }));

    expect(await screen.findByText('Brands Hatch Grand Prix')).toBeDefined();
  });

  it('groups sessions by the day they started', async () => {
    await renderSessions(
      session({ recordingId: 'a' }),
      session({ recordingId: 'b', startedAtUtc: '2026-08-24T11:00:00Z' }),
      session({ recordingId: 'c', startedAtUtc: '2026-08-22T12:00:00Z' }),
    );

    // Two days, and the track of each session.
    expect(await screen.findAllByRole('rowheader')).toHaveLength(2 + 3);
    expect(screen.getByText(/^Monday,? 24 August 2026$/)).toBeDefined();
    expect(screen.getByText(/^Saturday,? 22 August 2026$/)).toBeDefined();
  });

  it('puts sessions without a finished lap away, but keeps them within reach', async () => {
    await renderSessions(
      session({ recordingId: 'a' }),
      session({ recordingId: 'b', lapCount: 0, bestLapMs: undefined }),
    );

    const summary = await screen.findByText('1 session without a finished lap');
    const link = summary.closest('details')!.querySelector('a')!;
    expect(link.getAttribute('href')).toBe('/sessions/b');
  });

  it('says when no lap was valid', async () => {
    await renderSessions(session({ bestLapMs: undefined }));

    expect(await screen.findByRole('cell', { name: 'None' })).toBeDefined();
  });

  it('warns when a session stored no telemetry', async () => {
    // Laps were recorded and the upload never caught up, so opening it shows nothing.
    await renderSessions(session({ hasTelemetry: false }));

    expect(await screen.findByText(/No telemetry stored/)).toBeDefined();
  });

  it('marks a session driven with another account, and only that one', async () => {
    await renderSessions(session({ driverMismatch: true }), session({ recordingId: 'b' }));

    expect(await screen.findAllByText(/not linked to the uploader/)).toHaveLength(1);
  });

  it('links each session to its own page', async () => {
    await renderSessions(session());

    expect((await screen.findByRole('link')).getAttribute('href')).toBe(
      '/sessions/11111111-1111-1111-1111-111111111111',
    );
  });

  it('links to a driver when there are several, so that the session is only loaded once', async () => {
    await renderSessions(
      session(
        {},
        {
          recordings: [
            recording({ entryNumber: 4, hasTelemetry: false }),
            recording({ recordingId: 'b', entryNumber: 7, driverId: 'bo', driverName: 'Bo' }),
          ],
        },
      ),
    );

    const link = await screen.findByRole('link', { name: 'Suzuka, Grand Prix' });
    expect(link.getAttribute('href')).toBe(
      '/sessions/11111111-1111-1111-1111-111111111111?driver=7',
    );
  });

  it('survives a session whose track never resolved', async () => {
    await renderSessions(session({}, { trackName: undefined, layoutName: undefined }));

    expect(await screen.findByText('Unknown track')).toBeDefined();
  });

  it('fetches the next page and keeps the first', async () => {
    await renderRoutes({
      '/api/v1/sessions': {
        body: {
          sessions: [session({ recordingId: 'a', driverName: 'First' })],
          nextBefore: '2026-08-24T12:00:00Z',
          nextBeforeId: 'a',
        },
      },
      '/api/v1/sessions?before=2026-08-24T12%3A00%3A00Z&beforeId=a': {
        body: { sessions: [session({ recordingId: 'b', driverName: 'Second' })] },
      },
    });

    fireEvent.click(await screen.findByRole('button', { name: 'Show older sessions' }));

    expect(await screen.findByText('Second')).toBeDefined();
    expect(screen.getByText('First')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Show older sessions' })).toBeNull();
  });

  it('goes on with the keyboard at the first of the older ones', async () => {
    const next = { nextBefore: '2026-08-24T12:00:00Z', nextBeforeId: 'a' };
    const older = '/api/v1/sessions?before=2026-08-24T12%3A00%3A00Z&beforeId=a';
    const first = [
      session({ recordingId: 'a', driverName: 'First' }),
      session({ recordingId: 'e', driverName: 'Empty', lapCount: 0 }),
    ];
    const showOlder = async (sessions: StoredSession[]) => {
      await renderRoutes({
        '/api/v1/sessions': { body: { sessions: first, ...next } },
        [older]: { body: { sessions } },
      });
      const button = await screen.findByRole('button', { name: 'Show older sessions' });
      button.focus();
      await act(async () => fireEvent.click(button));
      await waitFor(() => {
        expect(button.isConnected).toBe(false);
        expect(document.activeElement).not.toBe(document.body);
      });
      return document.activeElement!;
    };

    // Before the empty one, which is in a list of its own below them.
    const focused = await showOlder([session({ recordingId: 'b', driverName: 'Second' })]);
    expect(focused.closest('tr')!.textContent).toContain('Second');
    cleanup();
    // A link in a list that is closed cannot have it.
    const other = await showOlder([session({ recordingId: 'c', lapCount: 0 })]);
    expect(other.textContent).toBe('2 sessions without a finished lap');
  });

  it('goes on with the keyboard when the button is pressed as soon as it is there', async () => {
    // Before React has run the effects that wait until the page is drawn.
    const press = new MutationObserver(() => {
      const button = screen.queryByRole('button', { name: 'Show older sessions' });
      if (button !== null) {
        press.disconnect();
        button.focus();
        button.click();
      }
    });
    press.observe(document.body, { childList: true, subtree: true });

    await renderRoutes({
      '/api/v1/sessions': {
        body: {
          sessions: [session({ recordingId: 'a', driverName: 'First' })],
          nextBefore: '2026-08-24T12:00:00Z',
          nextBeforeId: 'a',
        },
      },
      '/api/v1/sessions?before=2026-08-24T12%3A00%3A00Z&beforeId=a': {
        body: { sessions: [session({ recordingId: 'b', driverName: 'Second' })] },
      },
    });

    const row = (await screen.findByText('Second')).closest('tr')!;
    await waitFor(() => expect(row.contains(document.activeElement)).toBe(true));
  });

  it('can be tried again after a failure', async () => {
    const routes: Record<string, { status?: number; body: unknown }> = {
      '/api/v1/sessions': { status: 503, body: {} },
    };
    await renderRoutes(routes);

    const retry = await screen.findByRole('button', { name: 'Try again' });
    routes['/api/v1/sessions'] = { body: { sessions: [session()] } };
    fireEvent.click(retry);

    expect(await screen.findByText('Suzuka, Grand Prix')).toBeDefined();
    expect(screen.queryByText(/could not be loaded/)).toBeNull();
  });
});
