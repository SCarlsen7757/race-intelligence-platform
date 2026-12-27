import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CarTiming, StoredRecording } from '@race-intelligence/shared/history/contracts.ts';
import { drive } from '@race-intelligence/shared/testing/drive.ts';
import { renderApp } from '../testing/renderApp';

/** The session has the id of its first recording, which is Anna's. */
const ANNA = '11111111-1111-1111-1111-111111111111';
const BO = '22222222-2222-2222-2222-222222222222';
const BO_AGAIN = '33333333-3333-3333-3333-333333333333';

/** Which laps each recording has telemetry of, and which it saw the end of. */
const RECORDED: Record<string, { sampled: number[]; finished: number[]; fuel: number }> = {
  [ANNA]: { sampled: [1, 2, 3], finished: [1, 2], fuel: 50 },
  // The game crashed on lap 2.
  [BO]: { sampled: [1, 2], finished: [1], fuel: 30 },
  [BO_AGAIN]: { sampled: [2, 3, 4], finished: [2, 3], fuel: 30 },
};

const recording = (recordingId: string, entryNumber: number, driverName: string) =>
  ({
    recordingId,
    entryNumber,
    driverId: `id of ${driverName}`,
    simDriverId: `account of ${driverName}`,
    driverName,
    startedAtUtc: '2026-08-24T18:15:00Z',
    carName: `Car of ${driverName}`,
    driverMismatch: false,
    lapCount: 2,
    bestLapMs: 40_000,
    hasTelemetry: true,
  }) satisfies StoredRecording;

const SESSION = {
  sessionId: ANNA,
  startedAtUtc: '2026-08-24T18:15:00Z',
  trackName: 'Suzuka',
  layoutLengthMeters: 2000,
  sessionType: 2,
  recordings: [recording(ANNA, 0, 'Anna'), recording(BO, 3, 'Bo'), recording(BO_AGAIN, 3, 'Bo')],
};

const timing = (entryNumber: number, displayName: string, recordingIds: string[]): CarTiming => ({
  entryNumber,
  driverId: `id of ${displayName}`,
  displayName,
  isComputer: false,
  recordingIds,
  finishStatus: 1,
  position: entryNumber + 1,
  completedLaps: 1,
  pitVisits: [],
  laps: [{ lapNumber: 1, lapTimeMs: 40_000 + entryNumber, sectorMs: [], isValid: true }],
});
const TIMING = [timing(0, 'Anna', [ANNA]), timing(3, 'Bo', [BO, BO_AGAIN]), timing(5, 'Carl', [])];

const DRIVEN = drive(
  Array.from({ length: 4 }, () => ({ seconds: 40 })),
  (time, place) => ({
    simulationTime: time,
    trackPositionFraction: place,
    speed: 50,
    brake: 0,
    throttle: 1,
    steering: 0,
    gear: 4,
    sector: 1,
  }),
);

let requests: string[];
/** What the read service says of the session and its timing. */
let session: object;
let everybody: readonly CarTiming[];

function answer(path: string, query: URLSearchParams): unknown {
  if (path.endsWith('/timing')) {
    return everybody;
  }
  if (path.startsWith('/api/v1/sessions/')) {
    return session;
  }

  const [, id, rest] = /recordings\/([^/]+)\/(.*)$/.exec(path)!;
  const { sampled, finished, fuel } = RECORDED[id!]!;
  switch (rest) {
    case 'laps':
      return finished.map((lapNumber) => ({ lapNumber, lapTimeMs: 40_000, isValid: true }));
    case 'telemetry/laps':
      return sampled;
    case 'map-lap':
      return {};
    case 'operating-windows':
      return [];
    case 'pedals-and-gears':
      return sampled.map((lapNumber) => ({
        lapNumber,
        withPedals: 100,
        fullThrottle: id === BO ? 10 : 20,
        braking: 0,
        noPedals: 0,
        bothPedals: 0,
        gears: [100],
      }));
    case 'telemetry/trend':
      return {
        lapNumbers: sampled.flatMap((lap) => [lap, lap]),
        channels: {
          trackPositionFraction: sampled.flatMap(() => [0.3, 0.9]),
          fuelLeft: sampled.flatMap((lap) => [fuel - lap, fuel - lap - 0.5]),
        },
      };
    default: {
      const laps = query.get('lap')!.split(',').map(Number);
      return { recordingId: id, laps: DRIVEN.filter(({ lapNumber }) => laps.includes(lapNumber)) };
    }
  }
}

const driver = () => screen.getByLabelText<HTMLSelectElement>('Driver');
const choose = (value: string) =>
  act(async () => fireEvent.change(driver(), { target: { value } }));
const lapNames = () =>
  [...screen.getByLabelText<HTMLSelectElement>('Lap').options].map(({ value }) => Number(value));
const count = (part: string) => requests.filter((url) => url.includes(part)).length;

describe('a session that several drivers recorded', () => {
  beforeEach(() => {
    vi.stubGlobal('innerWidth', 1920);
    localStorage.clear();
    requests = [];
    session = SESSION;
    everybody = TIMING;
    vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
      const url = new URL(input as string, location.href);
      requests.push(url.pathname + url.search);
      return Promise.resolve(Response.json(answer(url.pathname, url.searchParams)));
    });
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('opens on the first of them, and the address says who that is', async () => {
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race`);

    await screen.findByRole('region', { name: 'Result' });
    expect(router.state.location.search).toEqual({ tab: 'race', driver: 0 });
    const groups = [...driver().querySelectorAll('optgroup')];
    expect(
      groups.map(({ label, children }) => [label, ...[...children].map((o) => o.textContent)]),
    ).toEqual([
      ['With telemetry', 'Anna', 'Bo'],
      ['Timing only', 'Carl'],
    ]);
  });

  it('ends what it was loading when somebody goes to another page', async () => {
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race&driver=0`);
    await screen.findByRole('region', { name: 'Result' });
    const signals: AbortSignal[] = [];
    vi.mocked(fetch).mockImplementation((_, init) => {
      signals.push(init!.signal!);
      return new Promise(() => {});
    });

    await act(async () => router.history.push(`/sessions/${ANNA}?tab=race&driver=3`));
    expect(signals.map(({ aborted }) => aborted)).toEqual([false]);
    await act(async () => router.history.push('/guide'));
    expect(signals.map(({ aborted }) => aborted)).toEqual([true]);
  });

  it('opens on the one who was chosen last in this browser', async () => {
    const first = await renderApp(`/sessions/${ANNA}`);
    await choose('3');
    // Nothing would be there to see of somebody without telemetry.
    await choose('5');
    first.unmount();

    const { router } = await renderApp(`/sessions/${ANNA}`);
    expect(router.state.location.search).toEqual({ driver: 3 });
  });

  it('shows whose recording an old address was about, in the session it is part of', async () => {
    const { router } = await renderApp(`/sessions/${BO_AGAIN}?driver=0&lap=3`);

    expect(router.state.location.pathname).toBe(`/sessions/${ANNA}`);
    expect(router.state.location.search).toEqual({ driver: 3, lap: 3 });
    expect(driver().selectedOptions[0]!.textContent).toBe('Bo');
  });

  it('goes on to the laps of another driver, and keeps the place on the track', async () => {
    const { router } = await renderApp(
      `/sessions/${ANNA}?driver=0&lap=1&ref=2&part=0.20000-0.40000`,
    );
    expect(lapNames()).toEqual([1, 2, 3]);
    const sessions = count(`/sessions/${ANNA}`);

    await act(async () =>
      fireEvent.change(screen.getByLabelText('Lap'), { target: { value: '2' } }),
    );
    expect(count(`/sessions/${ANNA}`)).toBe(sessions);

    await choose('3');
    expect(router.state.location.search).toEqual({ driver: 3, part: '0.20000-0.40000' });
    expect(lapNames()).toEqual([1, 2, 3, 4]);
    expect(screen.getByText(/Car of Bo/)).toBeDefined();
    expect(count('/timing')).toBe(1);
  });

  it('takes each lap from the recording that has it', async () => {
    await renderApp(`/sessions/${ANNA}?driver=3&lap=2&ref=1`);

    await waitFor(() => expect(screen.queryByText('Loading laps…')).toBeNull());
    const pedals = requests.filter((url) => url.includes('/telemetry?'));
    const asked = (id: string) =>
      pedals
        .filter((url) => url.includes(id))
        .flatMap((url) => /lap=([\d,]+)/.exec(url)![1]!.split(','));
    expect(new Set(asked(BO))).toEqual(new Set(['1', '2']));
    expect(new Set(asked(BO_AGAIN))).toEqual(new Set(['2', '3', '4']));
    expect(asked(ANNA)).toEqual([]);
  });

  it('compares with the laps of another driver, who are named', async () => {
    const { router } = await renderApp(`/sessions/${ANNA}?driver=0&lap=2`);
    const reference = () => screen.getByLabelText<HTMLSelectElement>('Reference');
    const groups = () =>
      [...reference().querySelectorAll('optgroup')].map(({ label, children }) => [
        label,
        ...[...children].map((option) => option.textContent),
      ]);
    expect(groups()).toEqual([
      ['Anna', 'Lap 1, 40.000, fastest', 'Lap 3, no time'],
      ['Fastest lap in this session of', 'Bo, 40.000'],
    ]);

    await act(async () => fireEvent.change(reference(), { target: { value: BO } }));
    expect(router.state.location.search).toEqual({ driver: 0, lap: 2, refSession: BO });
    await waitFor(() => expect(groups()[0]![0]).toBe('Bo'));
    expect(groups()[1]).toEqual(['Fastest lap in this session of', 'Anna']);

    // The same lap, which is in the recording of after the crash.
    await act(async () => fireEvent.change(reference(), { target: { value: '2' } }));
    expect(await screen.findByRole('columnheader', { name: 'Against Bo lap 2' })).toBeDefined();
    expect(requests.some((url) => url.includes(`${BO_AGAIN}/telemetry?`))).toBe(true);

    await act(async () => fireEvent.change(reference(), { target: { value: 'own' } }));
    expect(router.state.location.search).toEqual({ driver: 0, lap: 2 });
    expect(reference().value).toBe('1');
  });

  it('shows the car of whoever is chosen, over both recordings', async () => {
    await renderApp(`/sessions/${ANNA}?tab=car&driver=0&lap=1`);
    const fuel = async () => within(await screen.findByRole('region', { name: 'Fuel' }));
    expect((await fuel()).getByText('48.5')).toBeDefined();

    await choose('3');
    await waitFor(() => expect(screen.getByLabelText<HTMLSelectElement>('Lap').value).toBe('3'));
    expect((await fuel()).getByText('26.5')).toBeDefined();
    // Lap 2 is in both, and the second one has all of it.
    const rows = [...document.querySelectorAll('.pedals-gears tbody tr')];
    expect(
      rows.map((row) => [
        row.querySelector('th')!.textContent,
        row.querySelector('td')!.textContent,
      ]),
    ).toEqual([
      ['1', '10'],
      ['2', '20'],
      ['3', '20'],
      ['4', '20'],
    ]);
    await act(async () =>
      fireEvent.change(screen.getByLabelText('Lap'), { target: { value: '1' } }),
    );
    expect((await fuel()).getByText('28.5')).toBeDefined();

    await choose('0');
    await waitFor(() => expect(lapNames()).toEqual([1, 2, 3]));
    expect((await fuel()).getByText('47.5')).toBeDefined();
  });

  it('stays with the driver when the session becomes part of another one meanwhile', async () => {
    // Bo was alone in it when the page began to load, and the timing already knows better.
    session = { ...SESSION, sessionId: BO, recordings: [recording(BO, 0, 'Bo')] };
    const { promise: arrived, resolve: arrive } = Promise.withResolvers<void>();
    vi.mocked(fetch).mockImplementation(async (input) => {
      const url = new URL(input as string, location.href);
      const body = answer(url.pathname, url.searchParams);
      if (url.pathname.endsWith('/timing')) {
        session = SESSION;
      } else if (body === SESSION) {
        await arrived;
      }
      return Response.json(body);
    });
    const rendered = renderApp(`/sessions/${BO}?tab=race`);

    // The number that was Bo's is Anna's in the timing.
    await waitFor(() =>
      expect(document.querySelector('.page__details')?.textContent).toMatch(/^Race, Car of Bo, Bo/),
    );
    await waitFor(() => expect(session).toBe(SESSION));
    expect(screen.queryByText('Anna')).toBeNull();
    expect(screen.queryByRole('region', { name: 'Result' })).toBeNull();

    arrive();
    const { router } = await rendered;
    await waitFor(() => expect(router.state.location.pathname).toBe(`/sessions/${ANNA}`));
    expect(router.state.location.search).toEqual({ tab: 'race', driver: 3 });
    expect(driver().selectedOptions[0]!.textContent).toBe('Bo');
  });

  it('does not promise telemetry of somebody whose recording has none', async () => {
    session = {
      ...SESSION,
      recordings: SESSION.recordings.map((one) =>
        one.driverName === 'Anna' ? { ...one, hasTelemetry: false } : one,
      ),
    };
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race`);

    const result = within(await screen.findByRole('region', { name: 'Result' }));
    expect(result.getAllByText(', with telemetry')).toHaveLength(1);
    const groups = [...driver().querySelectorAll('optgroup')];
    expect(groups.map(({ children }) => [...children].map((o) => o.textContent))).toEqual([
      ['Bo'],
      ['Anna', 'Carl'],
    ]);
    expect(router.state.location.search).toEqual({ tab: 'race', driver: 3 });
  });

  it('loads the timing again when that is older than the session', async () => {
    everybody = [timing(0, 'Bo', [BO, BO_AGAIN]), timing(1, 'Anna', [ANNA])];
    vi.mocked(fetch).mockImplementation((input) => {
      const url = new URL(input as string, location.href);
      requests.push(url.pathname);
      const body = answer(url.pathname, url.searchParams);
      if (url.pathname.endsWith('/timing')) {
        everybody = TIMING;
      }
      return Promise.resolve(Response.json(body));
    });
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race&driver=3`);

    const result = within(await screen.findByRole('region', { name: 'Result' }));
    await waitFor(() => expect(result.getByText('Carl')).toBeDefined());
    expect(router.state.location.search).toEqual({ tab: 'race', driver: 3 });
    expect(driver().selectedOptions[0]!.textContent).toBe('Bo');
    expect(count('/timing')).toBe(2);
  });

  it('shows somebody who is there when the address names nobody of the session', async () => {
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race&driver=999`);

    await waitFor(() => expect(router.state.location.search).toEqual({ tab: 'race', driver: 0 }));
    expect(driver().selectedOptions[0]!.textContent).toBe('Anna');
  });

  it('has the laps of a driver without telemetry, and says that there is none', async () => {
    const { router } = await renderApp(`/sessions/${ANNA}?tab=race&driver=0`);
    const result = within(await screen.findByRole('region', { name: 'Result' }));
    await act(async () => fireEvent.click(result.getByText('Carl')));
    expect(router.state.location.search).toEqual({ tab: 'race', driver: 5 });
    expect(driver().value).toBe('5');

    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'Laps' })));
    expect(screen.getByText('No telemetry stored')).toBeDefined();
    expect(driver().value).toBe('5');
  });
});
