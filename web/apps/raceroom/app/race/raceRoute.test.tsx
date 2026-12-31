import type { LiveViewMessage, TowerRow } from '@race-intelligence/shared/live/contracts.ts';
import { drive } from '@race-intelligence/shared/testing/drive.ts';
import {
  LANE_SECONDS,
  simulateRace,
  type SimulatedCar,
} from '@race-intelligence/shared/testing/simulatedRace.ts';
import type { StoredRecording } from '@race-intelligence/shared/history/contracts.ts';
import {
  stubFetch,
  type FetchStub,
  type StubResponse,
} from '@race-intelligence/shared/testing/stubFetch.ts';
import { act, fireEvent, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { SlowFrame } from '../telemetry/contracts';
import { carFrame } from '../testing/carFrame';
import { allSent, FakeWebSocket, socket } from '../testing/fakeWebSocket';
import { renderApp } from '../testing/renderApp';

const PACE = 60;
const CAPTURED = { capturedAtUtc: '2026-01-01T12:00:00Z' };

const room = (sessionType: number, ...recordingIds: string[]): LiveViewMessage => ({
  type: 'roomList',
  rooms: [
    {
      roomId: 'room',
      gameKey: 'raceroom',
      trackName: 'Spa',
      layoutName: 'Grand Prix',
      sessionType,
      driverCount: 4,
      isReplay: false,
      recordingIds,
      publishers: [],
      lastUpdatedAtUtc: CAPTURED.capturedAtUtc,
    },
  ],
});

const car = (key: string, grid: number, more: Partial<SimulatedCar> = {}): SimulatedCar => ({
  key,
  classId: 'fast',
  pace: PACE,
  grid,
  ...more,
});

/** Ada has a collector. Ben stops once, and Cleo is in another class and gets lapped. */
const CARS = [
  car('Ben Blue', 1, { stops: [{ lap: 5, seconds: 10 }] }),
  car('Ada Ash', 4),
  car('Dan Drum', 9),
  car('Cleo Cole', 12, { classId: 'slow', pace: 75 }),
];

/** The time of the newest timing. */
let now = 0;

/** Every timing update from the newest one until then. The screen is only drawn at the end, which is all a test looks at. */
async function race(until: number, change: (row: TowerRow) => TowerRow = (row) => row) {
  await act(async () => {
    for (const { snapshot } of simulateRace({ cars: CARS, until })) {
      if (snapshot.sessionSeconds < now) {
        continue;
      }
      now = snapshot.sessionSeconds;
      socket().deliver({
        ...snapshot,
        drivers: snapshot.drivers.map((row) =>
          change(row.driverKey === 'Ada Ash' ? { ...row, tier: 'Self' } : row),
        ),
      });
    }
  });
}

const deliver = (...messages: LiveViewMessage[]) =>
  act(async () =>
    messages.forEach((message) =>
      socket().deliver(message.type === 'carFrame' ? { ...message, sessionSeconds: now } : message),
    ),
  );

const laps = (driverKey: string, count: number): LiveViewMessage => ({
  type: 'lapHistory',
  roomId: 'room',
  driverKey,
  truncated: false,
  laps: Array.from({ length: count }, (_, i) => ({
    lapNumber: i + 1,
    lapTimeMs: (PACE + i) * 1000,
    sectorMs: [],
    valid: i !== 1,
  })),
});

const lengthOf = (laps: number): LiveViewMessage => ({
  type: 'sessionState',
  roomId: 'room',
  layoutLengthMeters: 4000,
  raceLength: { laps, unit: 'Laps' },
});

const slow = (more: Partial<SlowFrame>) =>
  carFrame('Slow', {
    driverKey: 'Ada Ash',
    ...CAPTURED,
    sample: {},
    operatingWindows: [],
    ...more,
  });

const figure = (name: string) =>
  screen.getByText(name, { selector: 'dt' }).parentElement!.querySelector('dd')!.textContent;

const select = (name: string) =>
  act(async () => screen.getByRole('button', { name: new RegExp(name) }).click());

const classList = () => screen.queryByRole('list', { name: 'Classes' });

const warnings = () =>
  screen
    .queryAllByRole('listitem')
    .filter((item) => classList()?.contains(item) !== true)
    .map((item) => item.textContent);

const cells = (name: RegExp) =>
  [...screen.getByRole('row', { name }).querySelectorAll('td, th')].map((cell) => cell.textContent);

describe('the Race screen', () => {
  let reads: FetchStub;

  beforeEach(() => {
    now = 0;
    FakeWebSocket.instances = [];
    vi.stubGlobal('WebSocket', FakeWebSocket);
    vi.stubGlobal('innerWidth', 1920);
    reads = stubFetch({ '/api/v1/sessions': { body: { sessions: [] } } });
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
    reads.restore();
  });

  const open = async (sessionType = 2) => {
    const app = await renderApp('/rooms/room');
    await deliver(room(sessionType));
    return app;
  };

  /** Such as in the replay of a session from before the other cars were stored. */
  it('does not count one car alone', async () => {
    await open();
    await race(20);
    expect(figure('Position')).toMatch(/of 4/);

    const { snapshot } = [...simulateRace({ cars: CARS, until: 21 })].at(-1)!;
    await deliver({
      ...snapshot,
      drivers: snapshot.drivers.filter((row) => row.driverKey === 'Ada Ash'),
    });
    expect(figure('Position')).toMatch(/^\d$/);
  });

  it('shows a yellow sector, and green when it clears', async () => {
    await open();
    await race(20);
    const [last] = [...simulateRace({ cars: CARS, until: 20 })].slice(-1);
    const sectors = (yellow: boolean) => [
      { start: 0, yellow: false },
      { start: 0.3, yellow },
      { start: 0.7, yellow: false },
    ];
    const at = (seconds: number, yellow: boolean) =>
      deliver({
        ...last!.snapshot,
        sessionSeconds: last!.snapshot.sessionSeconds + seconds,
        sectors: sectors(yellow),
      });

    await at(1, true);
    expect(screen.getByRole('listbox', { name: /Yellow S2/ })).toBeDefined();
    await at(5, false);
    expect(screen.getByRole('listbox', { name: /Green S2/ })).toBeDefined();
    await at(9, false);
    expect(screen.queryByRole('listbox', { name: /Yellow|Green/ })).toBeNull();
  });

  it('opens on the driver with a collector, and follows only cars that have one', async () => {
    await open();
    expect(screen.getByText('No timing yet')).toBeDefined();
    await race(200);

    expect(figure('Position')).toBe('2of 4');
    expect(allSent()).toContainEqual({ type: 'focusDriver', driverKey: 'Ada Ash' });
    expect(allSent()).toContainEqual({ type: 'subscribeLapHistory', driverKey: 'Ada Ash' });

    await select('Ben Blue');
    expect(figure('Position')).toBe('1of 4');
    expect(allSent()).toContainEqual({ type: 'unfocusDriver', driverKey: 'Ada Ash' });
    expect(allSent()).toContainEqual({ type: 'subscribeLapHistory', driverKey: 'Ben Blue' });
    expect(allSent()).not.toContainEqual({ type: 'focusDriver', driverKey: 'Ben Blue' });
  });

  it('shows the gaps, and the laps that a car is down', async () => {
    await open();
    await race(280);

    expect(figure('Car ahead')).toMatch(/^3\.0Ben Blue/);
    expect(figure('Car behind')).toMatch(/^5\.0Dan Drum/);
    expect(cells(/Dan Drum/).slice(0, 5)).toEqual([
      '3',
      expect.anything(),
      'Dan Drum',
      '8.0',
      '5.0',
    ]);
    expect(cells(/Cleo Cole/)[3]).toBe('1 lap');
  });

  it('counts the laps left, and how many the fuel lasts beyond them', async () => {
    await open();
    await deliver(lengthOf(30));
    await race(250);
    expect(screen.getByText('Race, lap 5 of 30')).toBeDefined();
    expect(figure('Laps left')).toBe('26of 30');

    const fuel = (lapNumber: number, fuelLeftLiters: number) =>
      carFrame('Fast', {
        driverKey: 'Ada Ash',
        ...CAPTURED,
        simulationTime: lapNumber * PACE,
        lapNumber,
        sector: 1,
        speedMetersPerSecond: 50,
        steering: 0,
        engineRpm: 7000,
        fuelLeftLiters,
        brakePressureKiloNewtons: [],
      });
    await deliver(laps('Ada Ash', 3), fuel(2, 66), fuel(3, 64), fuel(4, 60));

    // 30 laps of fuel for the 25.9 that are left.
    expect(figure('Spare fuel')).toMatch(/^\+4\.1 laps60\.0 L2\.00 L a lap$/);
  });

  it('estimates the laps left when the race ends on the clock, also for a car that sends none', async () => {
    await open();
    await race(250);
    await deliver(slow({ clock: { secondsRemaining: 600, extraLap: false } }));
    await race(250.1);
    expect(figure('Laps left')).toBe('11estimate');
    expect(screen.getByText(/^Race, lap 5, 10:00 left$/)).toBeDefined();

    await select('Ben Blue');
    expect(figure('Laps left')).toBe('11estimate');
  });

  it('shows where a stop ends up, from a typed or a measured loss', async () => {
    await open();
    await race(250);
    const loss = screen.getByRole<HTMLInputElement>('spinbutton', { name: /Lost in a stop/ });
    expect(loss.placeholder).toBe('');
    expect(screen.getByText('no stop measured')).toBeDefined();
    expect(screen.queryByRole('listbox', { name: /After a stop/ })).toBeNull();

    fireEvent.change(loss, { target: { value: '4' } });
    expect(screen.getByRole('listbox', { name: 'After a stop: position 2' })).toBeDefined();
    fireEvent.change(loss, { target: { value: '6' } });
    expect(screen.getByRole('listbox', { name: 'After a stop: position 3' })).toBeDefined();
    expect(screen.getByText('typed in')).toBeDefined();

    fireEvent.change(loss, { target: { value: '' } });
    await race(420);
    expect(screen.getByText('1 stop measured')).toBeDefined();
    expect(Number(loss.placeholder)).toBeCloseTo(LANE_SECONDS + 10, 0);
    expect(screen.getByRole('listbox', { name: 'After a stop: position 3' })).toBeDefined();
  });

  it('has a circle on which every car can be chosen', async () => {
    await open();
    await race(250);
    const cars = () => screen.getAllByRole('option', { name: /position \d/ });
    const chosen = () =>
      cars()
        .find((it) => it.ariaSelected === 'true')
        ?.getAttribute('aria-label');
    expect(cars().map((it) => it.getAttribute('aria-label'))).toEqual([
      expect.stringMatching(/^Ada Ash, ASH, position \d, with telemetry$/),
      expect.stringMatching(/^Ben Blue, BLU, position \d$/),
      expect.stringMatching(/^Cleo Cole, COL, position \d$/),
      expect.stringMatching(/^Dan Drum, DRU, position \d$/),
    ]);
    expect(chosen()).toMatch(/^Ada Ash/);

    const dan = cars()[3]!;
    fireEvent.click(dan);
    expect(chosen()).toMatch(/^Dan Drum/);
    // Still the same one on the page, so the keyboard stays with it.
    expect(cars()[3]).toBe(dan);

    fireEvent.click(document.querySelectorAll('.doom__mark')[1]!);
    expect(chosen()).toMatch(/^Ben Blue/);
  });

  it('has a circle to go round with the keyboard, as one stop', async () => {
    await open();
    await race(250);
    const cars = screen.getAllByRole('option', { name: /position \d/ });
    expect(cars.filter((it) => it.tabIndex === 0)).toEqual([cars[0]]);

    act(() => cars[0]!.focus());
    const seen = [document.activeElement];
    for (let i = 0; i < 3; i++) {
      fireEvent.keyDown(document.activeElement!, { key: 'ArrowRight' });
      seen.push(document.activeElement);
    }
    expect(new Set(seen)).toEqual(new Set(cars));
    fireEvent.keyDown(document.activeElement!, { key: 'ArrowRight' });
    expect(document.activeElement).toBe(cars[0]);

    fireEvent.keyDown(document.activeElement!, { key: 'ArrowLeft' });
    expect(document.activeElement).toBe(seen[3]);
    expect(cars[0]!.ariaSelected).toBe('true');
    fireEvent.keyDown(document.activeElement!, { key: 'Enter' });
    expect(seen[3]!.ariaSelected).toBe('true');
    expect(document.activeElement).toBe(seen[3]);
  });

  it('has a circle that keeps the keyboard when the car that has it leaves', async () => {
    await open();
    await race(250);
    const car = (name: string) => screen.queryByRole('option', { name: new RegExp(`^${name},`) });
    act(() => car('Dan Drum')!.focus());
    await race(250.1, (row) =>
      row.driverKey === 'Dan Drum' ? { ...row, trackPositionFraction: null } : row,
    );
    expect(car('Dan Drum')).toBeNull();
    expect(document.activeElement).toBe(car('Ada Ash'));

    // Nobody to choose is only a picture.
    await race(250.2, (row) => ({ ...row, trackPositionFraction: null }));
    expect(screen.queryByRole('listbox')).toBeNull();
    expect(screen.getByRole('img', { name: 'The field round the lap' })).toBeDefined();
  });

  it('shows the lap in progress against the best, once there is a best', async () => {
    vi.useFakeTimers({ toFake: ['setInterval', 'clearInterval'] });
    await open();
    await deliver(lengthOf(30));
    await race(200);

    const frames = drive([{ seconds: 10 }, { seconds: 11 }, { seconds: 10 }], (clock, place) => ({
      clock,
      place,
    })).flatMap(({ lapNumber, channels }) =>
      channels.clock!.map((clock, i) =>
        carFrame('Fast', {
          driverKey: 'Ada Ash',
          ...CAPTURED,
          simulationTime: clock as number,
          trackPositionFraction: channels.place![i] as number,
          lapNumber,
          sector: 1,
          speedMetersPerSecond: 50,
          steering: 0,
          engineRpm: 7000,
          fuelLeftLiters: 40,
          brakePressureKiloNewtons: [],
        }),
      ),
    );
    await deliver(...frames.slice(0, 700));
    await act(async () => vi.advanceTimersByTime(200));
    expect(screen.getByRole('heading', { name: 'Lap 2' })).toBeDefined();
    expect(screen.queryByText(/Time lost/)).toBeNull();

    await deliver(...frames.slice(700));
    await deliver({
      ...(laps('Ada Ash', 2) as LiveViewMessage & { type: 'lapHistory' }),
      laps: [{ lapNumber: 2, lapTimeMs: 11_000, sectorMs: [], valid: true }],
    });
    await deliver(frames.at(-1)!);
    await act(async () => vi.advanceTimersByTime(200));
    expect(screen.getByRole('heading', { name: /^Lap 3 ?Lap 2, 11\.000$/ })).toBeDefined();
    expect(screen.getByText(/Time lost/)).toBeDefined();
    expect(screen.getByText(/^\u2212(0\.99|1\.00)\d$/)).toBeDefined();
  });

  it('lists the laps with fuel and tyres for a car with telemetry, and the times for any other', async () => {
    await open();
    await race(200);
    await deliver(laps('Ada Ash', 3), laps('Ben Blue', 3));
    expect(screen.getByRole('columnheader', { name: 'Most worn' })).toBeDefined();
    expect(screen.getByRole('row', { name: /^2 1:01\.000 not valid/ })).toBeDefined();

    await select('Ben Blue');
    await deliver(laps('Ben Blue', 3));
    expect(screen.queryByRole('columnheader', { name: 'Most worn' })).toBeNull();
    expect(screen.getByRole('row', { name: /^3 1:02\.000/ })).toBeDefined();
  });

  it('only mentions what is out of the ordinary', async () => {
    await open();
    await race(100);
    await deliver(slow({ sample: { flagYellow: 0, damageEngine: 1 } }));
    expect(warnings()).toEqual([]);

    await deliver(
      slow({
        sample: {
          flagYellow: 1,
          pitState: 1,
          damageSuspension: 0.63,
          incidentPoints: 30,
          maxIncidentPoints: 40,
        },
      }),
      {
        ...(lengthOf(30) as LiveViewMessage & { type: 'sessionState' }),
        pitWindow: { status: 'Open', start: 12, end: 20, unit: 'Laps' },
      },
    );
    expect(warnings()).toEqual([
      'Pit window open, lap 12 to lap 20',
      'Stop requested',
      'Yellow flag',
      'Suspension 63 %',
      'Incidents 30 of 40',
    ]);
  });

  it('has the same shape for a class in the circle as in the list by the tabs, and no logos', async () => {
    vi.stubGlobal(
      'Image',
      class {
        onload = () => {};
        set src(_address: string) {
          setTimeout(() => this.onload());
        }
      },
    );
    await open();
    // The game's own, of which there are logos.
    await race(100, (row) => ({
      ...row,
      simCarClassId: row.simCarClassId === 'fast' ? '13129' : '1703',
    }));
    await waitFor(() => expect(classList()!.querySelectorAll('image')).toHaveLength(2));
    expect(document.querySelectorAll('.timing image').length).toBeGreaterThan(0);

    const marks = (parent: Element) =>
      [...parent.querySelectorAll(':is(circle, rect, path)[fill^="var(--class-"]')].map(
        (mark) => `${mark.tagName} ${mark.getAttribute('fill')}`,
      );
    const listed = (name: string) =>
      marks(
        screen
          .getAllByRole('listitem')
          .find((item) => item.textContent === name)!
          .querySelector('svg')!,
      );
    const onCircle = (driver: string) =>
      [...document.querySelectorAll('.doom__circle g')]
        .filter((car) => car.querySelector('title')?.textContent?.startsWith(driver))
        .flatMap(marks);

    expect(listed('Hypercars')).toHaveLength(1);
    expect(listed('Hypercars')).not.toEqual(listed('GTR 3'));
    expect(onCircle('Ben Blue')).toEqual(listed('Hypercars'));
    expect(onCircle('Cleo Cole')).toEqual(listed('GTR 3'));
    expect(document.querySelector('.doom__circle image')).toBeNull();
  });

  it('has no list of classes when all cars are in the same one', async () => {
    await open();
    await race(100, (row) => ({ ...row, simCarClassId: 'fast' }));
    expect(classList()).toBeNull();
  });

  it('says only of a car that has stopped that it has', async () => {
    await open();
    await race(100, (row) => ({ ...row, pitStopStatus: row.driverKey === 'Ada Ash' ? 2 : 1 }));
    await deliver({
      ...(lengthOf(30) as LiveViewMessage & { type: 'sessionState' }),
      pitWindow: { status: 'Open', start: 12, end: 20, unit: 'Laps' },
    });
    expect(screen.getByText('Mandatory stop served')).toBeDefined();

    await select('Ben Blue');
    expect(screen.queryByText('Mandatory stop served')).toBeNull();
    expect(screen.getByText('Pit window open, lap 12 to lap 20')).toBeDefined();
  });

  it('is about lap times outside a race', async () => {
    await open(1);
    await race(200, (row) => ({
      ...row,
      bestLapMs: row.driverKey === 'Ada Ash' ? 60_000 : 60_250,
    }));

    expect(figure('Best lap')).toBe('1:00.000');
    expect(cells(/Dan Drum/)).toContain('0.250');
    expect(screen.queryByText('Laps left')).toBeNull();
    expect(screen.queryByRole('spinbutton')).toBeNull();
    expect(screen.getByRole('listbox', { name: 'The field round the lap' })).toBeDefined();
  });

  it('keeps the driver when the car leaves the timing, and says so', async () => {
    await open();
    await race(100);
    const [last] = simulateRace({ cars: CARS.slice(2), until: 0 });
    await deliver(last!.snapshot);

    expect(screen.getByText('Not in the timing')).toBeDefined();
    await select('Dan Drum');
    expect(figure('Position')).toBe('1of 2');
  });

  it('does not say that a sector is clear when the timing has stopped', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'performance'] });
    await open();
    const [first] = simulateRace({ cars: CARS, until: 0 });
    for (const [seconds, yellow] of [
      [1, true],
      [2, false],
    ] as const) {
      await deliver({
        ...first!.snapshot,
        sessionSeconds: first!.snapshot.sessionSeconds + seconds,
        sectors: [
          { start: 0, yellow },
          { start: 0.5, yellow: true },
        ],
      });
    }
    expect(screen.getByRole('listbox', { name: /Yellow S2, Green S1/ })).toBeDefined();

    await act(async () => vi.advanceTimersByTime(3100));
    expect(screen.queryByRole('listbox', { name: /Green/ })).toBeNull();
    expect(screen.getByRole('listbox', { name: /Yellow S2/ })).toBeDefined();
  });

  it('says that the timing has stopped as soon as the tab is shown again', async () => {
    vi.useFakeTimers({ toFake: ['performance'] });
    await open();
    await race(250);
    // The timers of a hidden tab are late, so here none of them has run.
    vi.advanceTimersByTime(3500);
    expect(screen.queryByText('No new timing')).toBeNull();

    await act(async () => void document.dispatchEvent(new Event('visibilitychange')));
    expect(screen.getByText('No new timing')).toBeDefined();
  });

  it('says when the timing has stopped, and is still about the race when the hub has closed it', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'performance'] });
    await open();
    await race(250);
    const dimmed = () => document.querySelector<HTMLElement>('.layout')!.dataset.stale;
    await act(async () => vi.advanceTimersByTime(2900));
    expect(dimmed()).toBe('false');

    await act(async () => vi.advanceTimersByTime(200));
    expect(screen.getByText('No new timing')).toBeDefined();
    expect(dimmed()).toBe('true');

    await deliver({
      type: 'error',
      code: 'roomClosed',
      message: 'The session has finished.',
      roomId: 'room',
    });
    await deliver({ type: 'roomList', rooms: [] });
    expect(screen.getByText('Session closed')).toBeDefined();
    expect(screen.getByText('The session has finished.')).toBeDefined();
    expect(screen.getByRole('heading', { name: 'Spa, Grand Prix' })).toBeDefined();
    expect(screen.getByText('Laps left')).toBeDefined();

    await deliver(room(2));
    await race(251);
    expect(screen.queryByText('No new timing')).toBeNull();
    expect(dimmed()).toBe('false');
  });

  describe('and the stored session', () => {
    const recording = (
      recordingId: string,
      entryNumber: number,
      simDriverId: string,
      more: Partial<StoredRecording> = {},
    ): StoredRecording => ({
      recordingId,
      entryNumber,
      startedAtUtc: CAPTURED.capturedAtUtc,
      endedAtUtc: CAPTURED.capturedAtUtc,
      driverId: `driver-${entryNumber}`,
      simDriverId,
      driverName: simDriverId,
      driverMismatch: false,
      lapCount: 4,
      hasTelemetry: true,
      ...more,
    });
    const BEN = recording('of-ben', 1, 'Ben Blue');
    const ADA = recording('of-ada', 4, 'Ada Ash');
    const ADA_STILL_SENDS: StoredRecording = { ...ADA };
    delete (ADA_STILL_SENDS as { endedAtUtc?: string }).endedAtUtc;
    const session = (...recordings: StoredRecording[]): StubResponse => ({
      body: {
        sessionId: 'the-race',
        startedAtUtc: CAPTURED.capturedAtUtc,
        sessionType: 2,
        recordings,
      },
    });
    const NOT_THERE: StubResponse = { status: 404, body: {} };
    const DOWN: StubResponse = { status: 503, body: {} };

    let stored: Record<string, StubResponse>;
    const answer = (ofBen: StubResponse, ofAda = ofBen) =>
      Object.assign(stored, {
        '/api/v1/sessions/of-ben': ofBen,
        '/api/v1/sessions/of-ada': ofAda,
      });

    beforeEach(() => {
      vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout'] });
      reads.restore();
      stored = { '/api/v1/sessions': { body: { sessions: [] } } };
      reads = stubFetch(stored);
    });

    const pass = (seconds: number) => act(async () => vi.advanceTimersByTimeAsync(seconds * 1000));
    const close = async () => {
      await deliver({ type: 'roomList', rooms: [] });
      await pass(0);
    };
    const drive = async (sessionType = 2) => {
      await open();
      await deliver(room(sessionType, 'of-ben', 'of-ada'));
      await race(200);
    };
    const link = (name = 'After the race') =>
      screen.queryByRole('link', { name })?.getAttribute('href');

    it('leads there with the same driver when it has closed', async () => {
      answer(session(BEN, ADA));
      await drive();
      expect(link()).toBeUndefined();
      expect(reads.requested.filter((path) => path.includes('of-'))).toEqual([]);

      await close();
      expect(screen.getByText('Session closed')).toBeDefined();
      expect(link()).toBe('/sessions/of-ada?driver=4');

      await select('Ben Blue');
      await pass(0);
      expect(link()).toBe('/sessions/of-ben?driver=1');

      // Without a collector there is nothing of this one, so it is somebody who has one.
      await select('Dan Drum');
      await pass(0);
      expect(link()).toBe('/sessions/of-ben?driver=1');
    });

    it('waits for the last laps, but not for ever', async () => {
      answer(session(BEN, ADA_STILL_SENDS));
      await drive(0);
      await close();
      expect(screen.getByText('Session closed, being stored')).toBeDefined();
      expect(link('After the session')).toBeUndefined();

      answer(session(BEN, ADA));
      await pass(3);
      expect(screen.getByText('Session closed')).toBeDefined();
      expect(link('After the session')).toBe('/sessions/of-ada?driver=4');
    });

    it('leads to what there is when a collector never says that it is done', async () => {
      answer(session(ADA_STILL_SENDS));
      await drive();
      await close();
      await pass(30);
      expect(screen.getByText('Session closed')).toBeDefined();
      expect(link()).toBe('/sessions/of-ada?driver=4');
    });

    it('does not wait for the game to leave the results of a race', async () => {
      answer(session(BEN, ADA_STILL_SENDS));
      await drive();
      await race(200.1, (row) => ({ ...row, finishStatus: 1 }));
      await pass(0);
      expect(link()).toBe('/sessions/of-ada?driver=4');

      // It does not go away again when that driver leaves, while the rest is sent, or when nobody answers.
      await race(200.2);
      expect(link()).toBe('/sessions/of-ada?driver=4');
      answer(session(BEN), DOWN);
      await close();
      expect(link()).toBe('/sessions/of-ada?driver=4');
      await pass(60);
      expect(link()).toBe('/sessions/of-ada?driver=4');
    });

    /** A slow device draws the newest, and not everything that was before it. */
    it('knows that a race is over when the one who finished has left before that was drawn', async () => {
      answer(session(BEN, ADA));
      await drive();
      const [last] = [...simulateRace({ cars: CARS, until: 200 })].slice(-1);
      const after = (seconds: number, finishStatus: number) => ({
        ...last!.snapshot,
        sessionSeconds: last!.snapshot.sessionSeconds + seconds,
        drivers: last!.snapshot.drivers
          .filter(({ driverKey }) => driverKey !== 'Dan Drum' || finishStatus === 1)
          .map((row) => (row.driverKey === 'Dan Drum' ? { ...row, finishStatus } : row)),
      });
      // From here on the page is drawing.
      await act(async () => socket().receive(after(0.1, 0)));
      await act(async () => socket().receive(after(0.2, 1)));
      expect(link()).toBeUndefined();

      await deliver(after(0.3, 0));
      await pass(0);
      expect(screen.queryByRole('row', { name: /Dan Drum/ })).toBeNull();
      expect(link()).toBe('/sessions/of-ada?driver=4');
    });

    it('says when there is none, and finds one that comes late', async () => {
      answer(NOT_THERE);
      await drive();
      await close();
      expect(screen.getByText('Session closed')).toBeDefined();
      await pass(20);
      expect(screen.getByText('Session closed, and not stored')).toBeDefined();

      answer(NOT_THERE, session(ADA));
      await pass(15);
      expect(link()).toBe('/sessions/of-ada?driver=4');
    });

    it('waits for the recording of the driver that was chosen, and takes the newest', async () => {
      answer(session(BEN), NOT_THERE);
      await drive();
      await close();
      expect(screen.getByText('Session closed, being stored')).toBeDefined();
      expect(link()).toBeUndefined();

      // Somebody else's is better than nothing, but it goes on looking.
      await pass(20);
      expect(link()).toBe('/sessions/of-ben?driver=1');
      const newer = { ...ADA, recordingId: 'newer', startedAtUtc: '2099-01-01T00:00:00Z' };
      answer(session(BEN), session(newer, ADA));
      await pass(15);
      expect(link()).toBe('/sessions/newer?driver=4');

      // Never to the one before, whatever becomes of the question.
      answer(DOWN);
      await select('Ben Blue');
      await pass(3);
      expect(link()).toBeUndefined();
    });

    it('goes on looking for a newer recording of the same driver', async () => {
      answer(NOT_THERE, session(ADA));
      await drive();
      await close();
      expect(link()).toBe('/sessions/of-ada?driver=4');

      answer(session({ ...ADA, recordingId: 'of-ben', startedAtUtc: '2099-01-01T00:00:00Z' }));
      await pass(3);
      expect(link()).toBe('/sessions/of-ben?driver=4');
    });

    it('does not say that there is none when it cannot ask', async () => {
      answer(NOT_THERE, DOWN);
      await drive();
      await close();
      await pass(20);
      expect(
        screen.getByText('Session closed, and stored sessions cannot be reached'),
      ).toBeDefined();
    });
  });

  it('leaves the message of the hub behind on the way to a page without live data', async () => {
    await open();
    await race(1);
    await deliver({ type: 'error', code: 'unknownDriver', message: 'Not there.', roomId: 'room' });
    expect(screen.getByText('Not there.')).toBeDefined();

    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'Sessions' })));
    expect(await screen.findByRole('heading', { name: 'Sessions' })).toBeDefined();
    expect(screen.queryByText('Not there.')).toBeNull();
  });

  it('has no stop to plan once somebody has finished, and one line to cross', async () => {
    await open();
    await deliver(lengthOf(30));
    await race(249);
    fireEvent.change(screen.getByRole('spinbutton'), { target: { value: '6' } });
    expect(screen.getByRole('listbox', { name: /After a stop/ })).toBeDefined();
    expect(figure('Laps left')).toBe('26of 30');

    await race(250, (row) => (row.driverKey === 'Ben Blue' ? { ...row, finishStatus: 1 } : row));
    expect(screen.getByText('Race, finished')).toBeDefined();
    expect(figure('Laps left')).toMatch(/^1/);
    expect(screen.queryByRole('spinbutton')).toBeNull();
    expect(screen.queryByRole('listbox', { name: /After a stop/ })).toBeNull();
  });

  it('starts afresh in another session', async () => {
    const app = await open();
    await deliver(laps('Ada Ash', 3));
    await race(420);
    await select('Ben Blue');
    await deliver(laps('Ben Blue', 6));
    expect(screen.getByText('1 stop measured')).toBeDefined();
    await select('Ada Ash');
    await deliver(
      slow({ clock: { secondsRemaining: 600, extraLap: false }, sample: { flagYellow: 1 } }),
    );
    expect(warnings()).not.toEqual([]);

    const [first] = (room(2) as LiveViewMessage & { type: 'roomList' }).rooms;
    await deliver({
      type: 'roomList',
      rooms: [first!, { ...first!, roomId: 'next', trackName: 'Monza' }],
    });
    await act(() => app.router.navigate({ to: '/rooms/$roomId', params: { roomId: 'next' } }));
    expect(screen.getByRole('heading', { name: 'Monza, Grand Prix' })).toBeDefined();
    expect(screen.getByText('No timing yet')).toBeDefined();

    const [start] = simulateRace({ cars: CARS, until: 0 });
    const { snapshot } = start!;
    await deliver({
      ...snapshot,
      roomId: 'next',
      drivers: snapshot.drivers.map((row) =>
        row.driverKey === 'Ada Ash' ? { ...row, tier: 'Self' } : row,
      ),
    });
    expect(allSent().filter((command) => command.type === 'focusDriver')).toHaveLength(3);
    expect(screen.getByText('no stop measured')).toBeDefined();
    expect(screen.getByText('By distance')).toBeDefined();
    expect(screen.getByText('Race, lap 1')).toBeDefined();
    expect(figure('Laps left')).toBe('—');
    expect(screen.queryByRole('columnheader', { name: 'Time' })).toBeNull();
    expect(warnings()).toEqual([]);
  });
});
