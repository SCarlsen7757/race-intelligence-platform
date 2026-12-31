import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { act, fireEvent, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { StoredLapSamples } from '@race-intelligence/shared/history/contracts.ts';
import { drive, durationOf, type DrivenLap } from '@race-intelligence/shared/testing/drive.ts';
import { renderApp } from '../testing/renderApp';

const HERE = '11111111-1111-1111-1111-111111111111';
const THERE = '22222222-2222-2222-2222-222222222222';
const LENGTH = 2000;

/** Lap 2 is the fastest, and lap 3 loses 0.3 s between 800 and 900 m. */
const DRIVEN: readonly DrivenLap[] = [
  { seconds: 41 },
  { seconds: 40 },
  { seconds: 40, loss: { from: 0.4, to: 0.45, seconds: 0.3 } },
  { seconds: 45 },
];

interface FakeSession {
  type: number;
  laps: readonly DrivenLap[];
  /** Laps that were finished. The others only have samples. */
  finished: number;
  sampled: readonly number[];
  layoutId?: string;
  driverId?: string;
  simDriverId?: string;
  driverName?: string;
  startedAtUtc?: string;
  /** Without an end. */
  goesOn?: boolean;
  /** What its samples have besides the usual. */
  channels?: (place: number, lap: DrivenLap) => Record<string, number | null>;
  /** The session with a lap to draw the circuit from. Its second lap is the one. */
  mapFrom?: string;
  /** On which laps the driver was in the pits. Without it the timing was not stored. */
  pitVisits?: readonly { inLap: number; outLap: number; stopped: boolean }[];
}

const summary = (
  id: string,
  {
    type,
    laps,
    layoutId = 'layout',
    driverId = 'ayrton',
    simDriverId = '4242',
    driverName = 'Ayrton',
    startedAtUtc = '2026-08-24T18:15:00Z',
    goesOn = false,
  }: FakeSession,
) => ({
  sessionId: id,
  startedAtUtc,
  trackName: 'Suzuka',
  layoutName: 'Grand Prix',
  layoutId,
  layoutLengthMeters: LENGTH,
  sessionType: type,
  recordings: [
    {
      recordingId: id,
      entryNumber: 0,
      startedAtUtc: '2026-08-24T18:16:30Z',
      ...(!goesOn && { endedAtUtc: '2026-08-24T19:16:30Z' }),
      driverId,
      simDriverId,
      driverName,
      driverMismatch: false,
      lapCount: laps.length,
      bestLapMs: Math.min(...laps.map(durationOf)) * 1000,
      hasTelemetry: true,
    },
  ],
});

const timingOf = (
  id: string,
  { laps, finished, pitVisits, driverName = 'Ayrton' }: FakeSession,
) => ({
  entryNumber: 0,
  driverId: 'ayrton',
  displayName: driverName,
  isComputer: false,
  finishStatus: 1,
  completedLaps: finished,
  recordingIds: [id],
  laps: laps.slice(0, finished).map((lap, i) => ({
    lapNumber: i + 1,
    lapTimeMs: durationOf(lap) * 1000,
    isValid: true,
    sectorMs: [],
  })),
  pitVisits,
});

interface Refusal {
  status: number;
  detail: string;
}

/** Everything the read service says about these sessions. `refuse` answers a lap request with an error. */
function serve(
  sessions: Record<string, FakeSession>,
  refuse: (laps: readonly number[], channels: string, session: string) => Refusal | null = () =>
    null,
): string[] {
  const requests: string[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const url = new URL(input as string, location.href);
    const [, id, rest] = /(?:recordings|sessions)\/?([^/]*)\/?(.*)$/.exec(url.pathname)!;
    const session = sessions[id!];
    if (rest === 'timing') {
      const cars = session?.pitVisits === undefined ? [] : [timingOf(id!, session)];
      return Promise.resolve(new Response(JSON.stringify(cars)));
    }
    requests.push(url.pathname + url.search);
    let status = 200;
    let body: unknown;

    if (id === '') {
      body = { sessions: Object.entries(sessions).map(([key, value]) => summary(key, value)) };
    } else if (session === undefined) {
      [status, body] = [404, { detail: 'No such session.' }];
    } else if (rest === '') {
      body = summary(id!, session);
    } else if (rest === 'laps') {
      body = session.laps.slice(0, session.finished).map((lap, i) => ({
        lapNumber: i + 1,
        lapTimeMs: durationOf(lap) * 1000,
        isValid: true,
      }));
    } else if (rest === 'map-lap') {
      const recordingId = session.mapFrom;
      body = recordingId === undefined ? {} : { lap: { recordingId, lapNumber: 2 } };
    } else if (rest === 'telemetry/laps') {
      body = session.sampled;
    } else {
      const asked = url.searchParams.get('lap')!.split(',').map(Number);
      const refusal = refuse(asked, url.searchParams.get('channels')!, id!);
      const channels = url.searchParams.get('channels')!.split(',');
      const samples = drive(session.laps, (time, place, lap) => ({
        simulationTime: time,
        trackPositionFraction: place,
        speed: 50,
        brake: 0,
        throttle: 1,
        steering: 0,
        gear: 4,
        sector: 1,
        ...session.channels?.(place, lap),
      })).map((lap) => ({
        ...lap,
        channels: Object.fromEntries(
          Object.entries(lap.channels).filter(([name]) => channels.includes(name)),
        ),
      }));
      [status, body] =
        refusal === null
          ? [200, { recordingId: id, laps: samples.filter((lap) => asked.includes(lap.lapNumber)) }]
          : [refusal.status, { detail: refusal.detail }];
    }

    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  });

  return requests;
}

/** Answers these requests with an error, until the function it gives is called. */
function breakDown(isBroken: (url: string) => boolean): () => void {
  const answer = vi.mocked(fetch).getMockImplementation()!;
  vi.mocked(fetch).mockImplementation((input, init) =>
    isBroken(input as string)
      ? Promise.resolve(new Response('{"detail":"Down."}', { status: 503 }))
      : answer(input, init),
  );

  return () => vi.mocked(fetch).mockImplementation(answer);
}

const SESSION: FakeSession = { type: 2, laps: DRIVEN, finished: 3, sampled: [1, 2, 3, 4] };
const lapSelect = () => screen.getByLabelText<HTMLSelectElement>('Lap');
const referenceSelect = () => screen.getByLabelText<HTMLSelectElement>('Reference');
/** The names of the rows. */
const traces = () =>
  [...document.querySelectorAll('.traces__row .traces__name')].map((name) =>
    name.firstChild!.textContent!.trim(),
  );
const show = (set: string) =>
  act(async () => fireEvent.change(screen.getByLabelText('Traces'), { target: { value: set } }));
const place = () => screen.getByRole('slider', { name: 'Place on the lap' });
const losses = () => within(screen.getByRole('region', { name: 'Largest losses' }));
const marked = async () =>
  (await screen.findByRole('table', { name: / m$/ })).querySelector('caption')!.textContent;

describe('the histograms of a stored session', () => {
  beforeEach(() => vi.stubGlobal('innerWidth', 1920));
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  /** Fast in the first half of the lap. The dampers move evenly from -100 to 100 mm/s. */
  const channels = (place: number) => ({
    speed: place < 0.5 ? 50 : 25,
    engineRpm: 6000,
    ...Object.fromEntries(
      ['Fl', 'Fr', 'Rl', 'Rr'].map((wheel) => [
        `suspensionVelocity${wheel}`,
        ((place * 40) % 1) * 0.2 - 0.1,
      ]),
    ),
  });
  const chart = async (name: string) => within(await screen.findByRole('region', { name }));

  it('has the middle value of both laps, and the four shares of the dampers', async () => {
    const requests = serve({ [HERE]: { ...SESSION, channels } });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&ref=2`);

    const dampers = (await chart('Damper speed')).getByRole('group', { name: 'Damper FL' });
    const [lap, reference] = [dampers.querySelector('b')!, dampers.querySelector('small')!];
    for (const text of [lap.textContent, reference.textContent.replace('Reference ', '')]) {
      const shares = text.split('\u2002').map(Number);
      expect(shares).toHaveLength(4);
      shares.forEach((share) => expect(Math.abs(share - 25)).toBeLessThan(6));
    }
    expect((await chart('Engine speed')).getByText('6000', { selector: 'b' })).toBeDefined();
    expect((await chart('Ride height')).getByText('Not recorded')).toBeDefined();
    await expectAccessible();

    // Only what is on screen, for both laps.
    const loaded = requests.filter((url) => url.includes('suspensionVelocityFl'));
    expect(loaded.map((url) => /lap=([\d,]+)/.exec(url)![1])).toEqual(['1', '2']);
    expect(loaded[0]).not.toMatch(/brakeTempFl|clutch|gear/);
  });

  it('loads only the fastest lap for the corners, and the others when they are to be seen', async () => {
    const laps = Array.from({ length: 12 }, (_, i) => ({ seconds: i === 5 ? 39 : 40 }));
    const requests = serve({
      [HERE]: { type: 2, laps, finished: 12, sampled: laps.map((_, i) => i + 1), channels },
    });
    const { router } = await renderApp(`/sessions/${HERE}?tab=histograms`);
    await chart('Speed');
    const withAll = () =>
      requests
        .filter((url) => url.includes('absActive'))
        .flatMap((url) => /lap=([\d,]+)/.exec(url)![1]!.split(',').map(Number));
    await waitFor(() => expect(withAll()).toEqual([6, 5, 7]));

    await act(() => router.navigate({ to: '.', search: { tab: 'laps' } }));
    await waitFor(() => expect(withAll()).toHaveLength(12));
    expect(new Set(withAll()).size).toBe(12);
  });

  it('can try again when the corners could not be loaded', async () => {
    let isDown = true;
    serve(
      {
        [HERE]: {
          ...SESSION,
          channels: (place) => ({ ...channels(place), brake: place > 0.5 && place < 0.6 ? 1 : 0 }),
        },
      },
      (_, asked) =>
        isDown && asked.includes('absActive') ? { status: 503, detail: 'Down.' } : null,
    );
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1`);

    expect(await screen.findByText('The corners could not be loaded.')).toBeDefined();
    expect(await chart('Damper speed')).toBeDefined();
    isDown = false;
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    expect(await screen.findByRole('option', { name: /^Corner 1,/ })).toBeDefined();
  });

  it('asks again only for the lap that failed', async () => {
    let isDown = true;
    const requests = serve({ [HERE]: { ...SESSION, channels } }, (laps, asked) =>
      isDown && asked.includes('suspensionVelocityFl') && laps[0] === 2
        ? { status: 503, detail: 'Down.' }
        : null,
    );
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&ref=2`);

    expect(await screen.findByText('Lap 2 could not be loaded.')).toBeDefined();
    const speed = await chart('Damper speed');
    isDown = false;
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    await waitFor(() => expect(speed.getAllByText('Reference')).toHaveLength(4));
    const loaded = requests.filter((url) => url.includes('suspensionVelocityFl'));
    expect(loaded.map((url) => /lap=([\d,]+)/.exec(url)![1])).toEqual(['1', '2', '2']);
  });

  it('does not blame the corners when only laps that are not needed failed', async () => {
    const laps = Array.from({ length: 12 }, (_, i) => ({ seconds: i === 1 ? 39 : 40 }));
    serve(
      { [HERE]: { type: 2, laps, finished: 12, sampled: laps.map((_, i) => i + 1), channels } },
      (asked) => (asked.includes(9) ? { status: 503, detail: 'Down.' } : null),
    );
    const { router } = await renderApp(`/sessions/${HERE}?tab=laps&lap=1&ref=2`);
    await screen.findByText('The laps could not be loaded.');

    await act(() => router.navigate({ to: '.', search: { tab: 'histograms', lap: 1, ref: 2 } }));
    await chart('Damper speed');
    expect(screen.queryByText('The corners could not be loaded.')).toBeNull();
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  });

  it('is not loading for ever when the other session has no lap to compare with', async () => {
    serve({
      [HERE]: { ...SESSION, channels },
      [THERE]: { ...SESSION, channels, finished: 3, sampled: [4] },
    });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&refSession=${THERE}`);

    await chart('Damper speed');
    await waitFor(() => expect(screen.queryByText('Loading laps…')).toBeNull());
  });

  it('can be about a part of the lap, which is in the address', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(
      `/sessions/${HERE}?tab=histograms&lap=1&part=0.60000-0.80000`,
    );

    const speed = await chart('Speed');
    expect(speed.getByText('90', { selector: 'b' })).toBeDefined();
    const part = screen.getByLabelText<HTMLSelectElement>('Part');
    expect(part.selectedOptions[0]!.textContent).toBe('1200 to 1600 m');

    await act(async () => fireEvent.change(part, { target: { value: '' } }));
    expect(router.state.location.search).not.toHaveProperty('part');
    expect(part.selectedOptions[0]!.textContent).toBe('Whole lap');
  });

  it('can try again when the laps could not be loaded', async () => {
    let isDown = true;
    serve({ [HERE]: { ...SESSION, channels } }, (_, asked) =>
      isDown && asked.includes('suspensionVelocityFl') ? { status: 503, detail: 'Down.' } : null,
    );
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&ref=2`);

    expect(await screen.findByText('Lap 1 could not be loaded.')).toBeDefined();
    isDown = false;
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    expect(await chart('Damper speed')).toBeDefined();
  });
});

describe('the scatter charts of a stored session', () => {
  beforeEach(() => vi.stubGlobal('innerWidth', 1920));
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  it('say what was not recorded, and what does not happen in the chosen part', async () => {
    const channels = (place: number) => ({
      accelerationLateral: 10,
      brake: place < 0.2 ? 1 : 0,
      ...Object.fromEntries(['Fl', 'Fr', 'Rl', 'Rr'].map((wheel) => [`wheelSpeed${wheel}`, 49])),
    });
    const requests = serve({ [HERE]: { ...SESSION, channels } });
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=1&part=0.60000-0.80000`);

    const chart = async (name: string) => (await screen.findByRole('region', { name })).textContent;
    expect(await chart('Slip when braking')).toContain('Not in this part');
    expect(await chart('Slip when accelerating')).toContain('Calculated');
    expect(await chart('Sideways G by steering')).toContain('Steering % of full lock');
    expect(await chart('Downforce by speed')).toContain('Not recorded');
    // The whole lap is driven with full throttle, but nothing says what the engine gives.
    expect(await chart('Power by engine speed')).toContain('Not recorded');
    await expectAccessible();
    const loaded = requests.filter((url) => url.includes('wheelSpeedFl'));
    expect(loaded).toHaveLength(2);
    expect(loaded[0]).not.toContain('suspensionTravel');
  });
});

it('a scatter chart without a line says nothing about a reference that it does not draw', async () => {
  serve({
    [HERE]: { ...SESSION, channels: () => ({ engineRpm: null }) },
    [THERE]: { ...SESSION, channels: () => ({ engineRpm: 6000 }) },
  });
  await renderApp(`/sessions/${HERE}?tab=scatter&lap=1&ref=1&refSession=${THERE}`);

  const chart = await screen.findByRole('region', { name: 'Engine speed by speed' });
  expect(chart.textContent).toBe('Engine speed by speed Not recorded');
});

describe('a scatter chart with a condition', () => {
  afterEach(() => vi.restoreAllMocks());

  it('does not say that a value was not recorded when the driver never met it', async () => {
    const channels = () => ({ throttle: 0.6, engineRpm: 6000, engineTorqueNewtonMetres: 400 });
    serve({ [HERE]: { ...SESSION, channels } });
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=1`);

    const power = await screen.findByRole('region', { name: 'Power by engine speed' });
    expect(power.textContent).toContain('Not on this lap');
  });

  it('says that only the lap never met it in this part', async () => {
    const channels = (from: number) => (place: number) => ({
      brake: place > from && place < from + 0.2 ? 1 : 0,
      ...Object.fromEntries(['Fl', 'Fr', 'Rl', 'Rr'].map((wheel) => [`wheelSpeed${wheel}`, 49])),
    });
    serve({
      [HERE]: { ...SESSION, channels: channels(0) },
      [THERE]: { ...SESSION, channels: channels(0.6) },
    });
    const reference = `ref=1&refSession=${THERE}`;
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=1&${reference}&part=0.60000-0.80000`);

    const slip = await screen.findByRole('region', { name: 'Slip when braking' });
    expect(slip.textContent).toContain('Speed km/h');
    expect(slip.textContent).toContain('FLNot in this part');
  });

  it('says that it was not recorded when nobody knows about the condition', async () => {
    const channels = () => ({ engineRpm: 6000, engineTorqueNewtonMetres: 400, throttle: null });
    serve({ [HERE]: { ...SESSION, channels } });
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=1`);

    const power = await screen.findByRole('region', { name: 'Power by engine speed' });
    expect(power.textContent).toContain('Not recorded');
  });
});

describe('the charts over many laps', () => {
  afterEach(() => vi.restoreAllMocks());
  const NOT_TIMED: FakeSession = {
    ...SESSION,
    laps: Array.from({ length: 8 }, (_, i) => ({ seconds: 40 + i })),
    finished: 8,
    sampled: [1, 2, 3, 4, 5, 6, 7, 8],
    // Another speed on each lap: 144 km/h on the first, and 3.6 more on every next one.
    channels: (_, { seconds }) => ({ speed: seconds }),
  };
  /** Two stints: laps 1 to 4, and 5 to 8. */
  const LONG = { ...NOT_TIMED, pitVisits: [{ inLap: 4, outLap: 5, stopped: true }] };
  const lapsIn = (requests: readonly string[]) =>
    requests
      .filter((url) => url.includes('every='))
      .map((url) => new URL(url, location.href).searchParams.get('lap'));
  const chosen = () => screen.getByRole('combobox', { name: 'Over' });

  it('count the stint of each lap, and nothing that was in the pits', async () => {
    const requests = serve({ [HERE]: LONG });
    const { router } = await renderApp(`/sessions/${HERE}?tab=histograms&lap=2&ref=7`);

    fireEvent.change(await screen.findByRole('combobox', { name: 'Over' }), {
      target: { value: 'stint' },
    });

    await screen.findByText('Laps 2 to 3 against laps 6 to 8');
    await waitFor(() => expect(lapsIn(requests)).toEqual(['2,3', '6,7,8']));
    expect(router.state.location.search).toMatchObject({ over: 'stint' });
    // The middle of all samples together, and not of one of the laps: 147.6 and 151.2, and up to 169.2.
    const speed = await screen.findByRole('region', { name: 'Speed' });
    expect(speed.querySelector('b')!.textContent).toBe('151');
    expect(speed.querySelector('small.reference, p small')!.textContent).toContain('166');
    expect(screen.queryByRole('button', { name: 'Export CSV' })).toBeNull();
    await expectAccessible();
  });

  it('have no reference when it is from the same laps', async () => {
    const requests = serve({ [HERE]: LONG });
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=2&ref=7&over=all`);

    const words = 'Laps 2 to 8, and the reference is from the same laps';
    await screen.findByText(words);
    await screen.findByRole('region', { name: 'Traction circle' });
    expect(lapsIn(requests)).toEqual(['2,3,6,7,8']);
    expect(screen.queryByText('Loading laps…')).toBeNull();
  });

  it('find the stints of a reference in its own session', async () => {
    const other = { ...LONG, pitVisits: [{ inLap: 6, outLap: 7, stopped: true }] };
    const requests = serve({ [HERE]: LONG, [THERE]: other });
    await renderApp(`/sessions/${HERE}?tab=scatter&lap=7&ref=3&refSession=${THERE}&over=stint`);

    await screen.findByText('Laps 6 to 8 against laps 2 to 5');
    await waitFor(() => expect(lapsIn(requests)).toEqual(['6,7,8', '2,3,4,5']));
  });

  it('do not wait for a reference that has no lap to compare with', async () => {
    serve({ [HERE]: LONG, [THERE]: { ...LONG, sampled: [] } });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=2&ref=3&refSession=${THERE}&over=stint`);

    await screen.findByRole('region', { name: 'Speed' });
    expect(screen.queryByText('Loading laps…')).toBeNull();
  });

  it('take their own session for what it is, however the address writes it', async () => {
    const id = 'aaaaaaaa-1111-1111-1111-111111111111';
    const requests = serve({ [id]: LONG, [id.toUpperCase()]: LONG });
    await renderApp(
      `/sessions/${id}?tab=scatter&lap=2&ref=3&refSession=${id.toUpperCase()}&over=all`,
    );

    await screen.findByText(/^Laps 2 to 8/);
    expect(lapsIn(requests)[0]).toBe('2,3,6,7,8');
  });

  it('ask for fewer samples when there are more than expected', async () => {
    const requests = serve({ [HERE]: LONG }, (_, __) =>
      requests.some((url) => url.includes('every=2')) || !requests.at(-1)!.includes('every=')
        ? null
        : { status: 400, detail: 'Too many.' },
    );
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=2&over=stint`);

    await screen.findByRole('region', { name: 'Speed' });
    expect(requests.some((url) => url.includes('lap=2,3') && url.includes('every=2'))).toBe(true);
    expect(screen.queryByText('Too many.')).toBeNull();
  });

  it('mark nothing, and keep what is marked on the lap', async () => {
    serve({ [HERE]: LONG });
    const { router } = await renderApp(
      `/sessions/${HERE}?tab=histograms&lap=2&over=stint&moments=histogram-speed_0_100_`,
    );

    await screen.findByRole('region', { name: 'Speed' });
    expect(screen.queryByRole('group', { name: 'Moments' })).toBeNull();
    fireEvent.change(chosen(), { target: { value: '' } });
    await screen.findByRole('group', { name: 'Moments' });
    expect(router.state.location.search).not.toHaveProperty('over');
  });

  it('say so when nobody knows the stints', async () => {
    serve({ [HERE]: NOT_TIMED });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=2&over=stint`);
    await screen.findByText(/Nobody knows the stints/);
    expect(screen.queryByText('Loading laps…')).toBeNull();
  });

  it('say so when no lap of the stint counts', async () => {
    serve({ [HERE]: { ...LONG, pitVisits: [{ inLap: 1, outLap: 2, stopped: true }] } });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&over=stint`);
    await screen.findByText(/None of these laps count/);
    expect(screen.queryByText('Loading laps…')).toBeNull();
  });
});

describe('marked moments', () => {
  /** Every chart is 400 by 216 pixels, and the plot in it is 200 high. */
  beforeEach(() => {
    vi.stubGlobal('innerWidth', 1920);
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(400);
    vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(216);
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(
      new DOMRect(0, 0, 400, 216),
    );
  });
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  /** From 100 to 200 km/h, evenly, and braking in the last quarter. */
  const channels = (place: number) => ({
    speed: (100 + 100 * place) / 3.6,
    brake: place > 0.75 ? 1 : 0,
    accelerationLateral: 20 * place - 10,
    accelerationLongitudinal: 10 * place - 5,
  });
  const over = (name: string) => screen.findByRole('slider', { name: `Mark moments in ${name}` });
  const label = () => screen.queryByRole('group', { name: 'Moments' })?.textContent;
  const drag = async (chart: HTMLElement, from: [number, number], to: [number, number]) => {
    const at = ([clientX, clientY]: [number, number]) => ({ clientX, clientY, pointerId: 1 });
    fireEvent.pointerDown(chart, { button: 0, ...at(from) });
    fireEvent.pointerMove(chart, at(to));
    await act(async () => fireEvent.pointerUp(chart, at(to)));
  };

  it('are chosen in a histogram, and are found on every tab and lap', async () => {
    const requests = serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=histograms&lap=1`);
    const chart = await over('Speed');
    const before = requests.length;

    await drag(chart, [100, 50], [200, 50]);
    const { moments } = router.state.location.search as { moments: string };
    expect(moments).toMatch(/^histogram-speed_0_\d+_\d+$/);
    expect(label()).toMatch(/^Speed \d+ to \d+ km\/hClear$/);
    expect(requests).toHaveLength(before);

    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'Laps' })));
    await waitFor(() => expect(traces()[0]).toBe('Moments'));
    await act(async () => fireEvent.change(lapSelect(), { target: { value: '2' } }));
    expect(router.state.location.search).toMatchObject({ moments });
    await waitFor(() => expect(traces()[0]).toBe('Moments'));

    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Clear' })));
    expect(router.state.location.search).not.toHaveProperty('moments');
    expect(traces()).not.toContain('Moments');
  });

  it('are a box in a scatter chart, that has no end at the edge', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=scatter&lap=1`);
    const chart = await over('Traction circle');

    await drag(chart, [200, 100], [400, 0]);
    const search = () => router.state.location.search as { moments?: string };
    expect(search().moments).toMatch(/^scatter-traction_0_[-\d.]+__[-\d.]+_$/);

    // Nearly flat, so it is only about the values across.
    await drag(chart, [100, 100], [200, 101]);
    expect(search().moments).toMatch(/^scatter-traction_0_[-\d.]+_[-\d.]+__$/);

    await drag(chart, [100, 100], [101, 100]);
    expect(search()).not.toHaveProperty('moments');
  });

  it('go to where the button is let go, also in a small box', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=scatter`);
    const chart = await over('Traction circle');

    fireEvent.pointerDown(chart, { button: 0, clientX: 200, clientY: 100, pointerId: 1 });
    await act(async () => fireEvent.pointerUp(chart, { clientX: 205, clientY: 97, pointerId: 1 }));
    const { moments, ...laps } = router.state.location.search as Record<string, unknown>;
    expect(moments).toMatch(/^scatter-traction_0(_-?[\d.]+){4}$/);
    // Both are named, because another lap can become the fastest.
    expect(laps).toEqual({ tab: 'scatter', lap: 3, ref: 2 });

    // Straight to the side it is still only about the values across.
    await drag(chart, [200, 100], [205, 100]);
    expect(router.state.location.search).toMatchObject({
      moments: expect.stringMatching(/^scatter-traction_0(_-?[\d.]+){2}__$/) as string,
    });
  });

  it('are marked by one finger, and not at all when the page takes it over', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=scatter&lap=1`);
    const chart = await over('Traction circle');

    fireEvent.pointerDown(chart, { button: 0, clientX: 100, clientY: 100, pointerId: 1 });
    fireEvent.pointerMove(chart, { clientX: 200, clientY: 50, pointerId: 1 });
    await act(async () => fireEvent.pointerUp(chart, { pointerId: 2 }));
    await act(async () => fireEvent.pointerCancel(chart, { pointerId: 1 }));
    await act(async () => fireEvent.blur(chart));
    expect(router.state.location.search).not.toHaveProperty('moments');
  });

  it('can be marked with the keyboard', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=histograms&lap=1`);
    const chart = await over('Speed');

    fireEvent.keyDown(chart, { key: 'ArrowLeft' });
    expect(chart.getAttribute('aria-valuetext')).toMatch(/^Speed [\d.]+ km\/h$/);
    fireEvent.keyDown(chart, { key: 'ArrowRight', shiftKey: true });
    fireEvent.keyDown(chart, { key: 'ArrowRight', shiftKey: true });
    expect(router.state.location.search).not.toHaveProperty('moments');
    await act(async () => fireEvent.keyUp(chart, { key: 'Shift' }));
    expect(label()).toMatch(/^Speed \d+ to \d+ km\/h/);

    await act(async () => fireEvent.keyDown(chart, { key: 'Escape' }));
    expect(router.state.location.search).not.toHaveProperty('moments');
  });

  it('can be a low box by keyboard, because every step is meant', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=scatter&lap=1`);
    const chart = await over('Traction circle');
    const press = async (...keys: string[]): Promise<string | undefined> => {
      keys.forEach((key) => fireEvent.keyDown(chart, { key, shiftKey: true }));
      await act(async () => fireEvent.keyUp(chart, { key: 'Shift' }));
      return (router.state.location.search as { moments?: string }).moments;
    };

    // Back where it began there is nothing to mark.
    expect(await press('ArrowRight', 'ArrowUp', 'ArrowLeft', 'ArrowDown')).toBeUndefined();
    const around = [...Array<string>(7).fill('ArrowUp'), ...Array<string>(7).fill('ArrowDown')];
    expect(await press(...around, 'ArrowRight')).toMatch(/^scatter-traction_0(_-?[\d.]+){2}__$/);

    expect(await press('ArrowRight', 'ArrowRight')).toMatch(/^scatter-traction_0(_-?[\d.]+){2}__$/);
    const many = Array<string>(10).fill('ArrowRight');
    expect(await press('ArrowUp', ...many)).toMatch(/^scatter-traction_0(_-?[\d.]+){4}$/);
  });

  it('load what they are found with, and say so when that fails', async () => {
    let isDown = true;
    const requests = serve({ [HERE]: { ...SESSION, channels } }, (_, asked) =>
      isDown && asked.includes('accelerationLateral') ? { status: 503, detail: 'Down.' } : null,
    );
    await renderApp(`/sessions/${HERE}?moments=scatter-traction_0_0___`);
    await waitFor(() => expect(label()).toContain('could not be loaded'));
    expect(traces()).toContain('Speed');
    expect(traces()).not.toContain('Moments');

    isDown = false;
    const button = within(screen.getByRole('group', { name: 'Moments' })).getByText('Try again');
    await act(async () => fireEvent.click(button));
    await waitFor(() => expect(traces()[0]).toBe('Moments'));
    const asked = requests.filter((url) => url.includes('accelerationLateral'));
    expect(asked).toHaveLength(2);
    expect(asked[0]).not.toContain('steering');
  });

  it('say so when they are not on the lap, and are none when a link makes no sense', async () => {
    serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?moments=histogram-speed_0_900_`);
    await waitFor(() => expect(label()).toContain('not on this lap'));

    await act(async () =>
      router.navigate({ to: '.', search: { moments: 'histogram-nothing_0_1_2' } } as never),
    );
    await marked();
    expect(label()).toBeUndefined();
  });

  it('can be only those of one kind, on both laps', async () => {
    const requests = serve({ [HERE]: { ...SESSION, channels } });
    const { router } = await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&ref=2`);
    const middle = async () =>
      (await screen.findByRole('region', { name: 'Speed' })).querySelector('b + b, div b')!
        .textContent;
    expect(await middle()).toBe('150');
    const before = requests.length;

    const when = screen.getByLabelText('When');
    await act(async () => fireEvent.change(when, { target: { value: 'braking' } }));
    expect(router.state.location.search).toMatchObject({ when: 'braking' });
    expect(Number(await middle())).toBeGreaterThan(180);
    expect(requests).toHaveLength(before);

    await act(async () => fireEvent.change(when, { target: { value: 'rolling' } }));
    const speed = await screen.findByRole('region', { name: 'Speed' });
    expect(speed.textContent).toContain('No such moments');
    const damper = await screen.findByRole('region', { name: 'Damper speed' });
    expect(damper.textContent).toContain('Not recorded');
  });
});

describe('exporting laps', () => {
  afterEach(() => {
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
  });

  /** What was saved, by the name of the file. */
  const catchFiles = () => {
    const files: Record<string, Blob> = {};
    let last: Blob;
    vi.stubGlobal(
      'URL',
      class extends URL {
        static override createObjectURL(blob: Blob) {
          last = blob;
          return 'blob:file';
        }
        static override revokeObjectURL() {}
      },
    );
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (
      this: HTMLAnchorElement,
    ) {
      files[this.download] = last;
    });
    return files;
  };
  const press = async () =>
    act(async () => fireEvent.click(await screen.findByRole('button', { name: 'Export CSV' })));
  const read = async (file: Blob) =>
    (await file.text()).split('\r\n').map((line) => line.split(','));

  it('saves both laps with the traces on screen, also from another session', async () => {
    const files = catchFiles();
    serve({
      [HERE]: SESSION,
      [THERE]: {
        ...SESSION,
        simDriverId: '5151',
        driverName: 'Nelson',
        startedAtUtc: '2026-08-23T18:15:00Z',
      },
    });
    await renderApp(`/sessions/${HERE}?lap=3&ref=2&refSession=${THERE}`);
    await marked();
    await press();

    await waitFor(() => expect(Object.keys(files)).toEqual(['suzuka-grand-prix-lap-3-lap-2.csv']));
    const lines = await read(files['suzuka-grand-prix-lap-3-lap-2.csv']!);
    expect(lines[0]!.slice(1)).toEqual([
      'Driver',
      'Driver ID',
      'Lap',
      'Time (s)',
      'Place (m)',
      'Speed (km/h)',
      'Brake (%)',
      'Throttle (%)',
      'Steering (% of full lock)',
      'Gear',
    ]);
    // When the session began, and not this driver's recording of it.
    expect(lines[1]!.slice(0, 5)).toEqual(['2026-08-24T18:15:00Z', 'Ayrton', '4242', '3', '0']);
    expect(lines[1]!.slice(6)).toEqual(['180', '0', '100', '0', '4']);
    // The clock of the samples, and not the slower one of the positions.
    expect(lines.slice(1, 4).map((line) => line[4])).toEqual(['0', '0.02', '0.04']);
    expect([...new Set(lines.slice(1, -1).map((line) => line.slice(0, 4).join(' ')))]).toEqual([
      '2026-08-24T18:15:00Z Ayrton 4242 3',
      '2026-08-23T18:15:00Z Nelson 5151 2',
    ]);
    // 50 samples a second.
    expect(lines.filter((line) => line[3] === '2')).toHaveLength(2000);
  });

  it('has the charts of the tab, and nothing about what is limited or marked', async () => {
    const files = catchFiles();
    serve({ [HERE]: { ...SESSION, channels: () => ({ engineRpm: 6000 }) } });
    await renderApp(`/sessions/${HERE}?tab=histograms&lap=1&when=braking&part=0.1-0.2`);
    await press();

    await waitFor(() => expect(Object.keys(files)).toHaveLength(1));
    const [head, ...lines] = await read(Object.values(files)[0]!);
    expect(head).toContain('Engine speed (rpm)');
    expect(head).toContain('Damper FL (mm/s)');
    expect(lines.filter((line) => line[3] === '1')).toHaveLength(2050);
    expect(lines[0]![head!.indexOf('Engine speed (rpm)')]).toBe('6000');
  });

  it('says so when it fails, and can be done again', async () => {
    const files = catchFiles();
    let isDown = false;
    serve({ [HERE]: SESSION }, () => (isDown ? { status: 503, detail: 'Down.' } : null));
    await renderApp(`/sessions/${HERE}`);
    await marked();

    isDown = true;
    await press();
    expect(await screen.findByText('The laps could not be exported.')).toBeDefined();
    expect(files).toEqual({});

    isDown = false;
    await press();
    await waitFor(() => expect(Object.keys(files)).toHaveLength(1));
    expect(screen.queryByText('The laps could not be exported.')).toBeNull();
  });
});

describe('comparing the laps of a stored session', () => {
  beforeEach(() => {
    // jsdom lays nothing out, and a mouse position only means something on a surface with a width.
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1000);
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(
      new DOMRect(0, 0, 1000, 500),
    );
    HTMLElement.prototype.setPointerCapture = () => {};
  });
  afterEach(() => vi.restoreAllMocks());

  it('opens with the latest valid lap against the fastest, and marks the largest loss', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}`);

    expect(screen.getByRole('heading', { name: 'Suzuka, Grand Prix' })).toBeDefined();
    const loss = await screen.findByRole('button', { name: /^\+0\.\d+ \d+ to \d+ m$/ });
    expect(lapSelect().value).toBe('3');
    expect(referenceSelect().value).toBe('2');
    expect(loss.getAttribute('aria-pressed')).toBe('true');

    const [, seconds, from, to] = /\+(0\.\d+) (\d+) to (\d+) m/.exec(loss.textContent)!;
    expect(Number(seconds)).toBeCloseTo(0.3, 1);
    expect(Number(from)).toBeGreaterThan(780);
    expect(Number(to)).toBeLessThan(920);
    await expectAccessible();
  });

  it('puts another lap on screen and in the address, without loading the session again', async () => {
    const requests = serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();
    const before = requests.length;

    await act(async () => fireEvent.click(screen.getByRole('button', { name: /^Lap 1,/ })));

    await waitFor(() => expect(lapSelect().value).toBe('1'));
    expect(router.state.location.search).toEqual({ lap: 1 });
    expect(requests).toHaveLength(before);
  });

  it('still has the laps after a visit to a tab without them', async () => {
    const requests = serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}`);
    await marked();
    const show = (tab: string) =>
      act(async () => fireEvent.click(screen.getByRole('link', { name: tab })));
    await show('Pace');
    expect(screen.queryByLabelText('Reference')).toBeNull();
    const before = requests.length;

    await show('Laps');
    expect(await screen.findByRole('button', { name: /^\+0\.\d+ \d+ to \d+ m$/ })).toBeDefined();
    expect(requests.slice(before).filter((url) => url.includes('/telemetry'))).toEqual([]);
  });

  it('shows what a link says', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?lap=1&ref=3&part=0.10000-0.20000`);

    expect(await marked()).toBe('200 to 400 m');
    expect(lapSelect().value).toBe('1');
    expect(referenceSelect().value).toBe('3');
  });

  it('falls back to the defaults when a link names what does not exist', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?lap=99&ref=3&part=nonsense`);

    await marked();
    expect(lapSelect().value).toBe('3');
    expect(referenceSelect().value).toBe('2');
  });

  it('marks a part with the mouse, and writes it in the address when the button is let go', async () => {
    serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();

    fireEvent.pointerDown(place(), { button: 0, clientX: 100, pointerId: 1 });
    fireEvent.pointerMove(place(), { clientX: 250, pointerId: 1 });
    expect(await marked()).toBe('200 to 500 m');
    expect(router.state.location.search).toEqual({});

    await act(async () => fireEvent.pointerUp(place(), { clientX: 250, pointerId: 1 }));
    expect(router.state.location.search).toEqual({ lap: 3, ref: 2, part: '0.10000-0.25000' });
    expect(await marked()).toBe('200 to 500 m');
  });

  it('writes the last place in the address, also when the button is let go at once', async () => {
    serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();

    // Nothing is drawn in between.
    await act(async () => {
      fireEvent.pointerDown(place(), { button: 0, clientX: 100, pointerId: 1 });
      fireEvent.pointerMove(place(), { clientX: 200, pointerId: 1 });
      fireEvent.pointerUp(place(), { clientX: 250, pointerId: 1 });
    });
    expect(router.state.location.search).toMatchObject({ part: '0.10000-0.25000' });
  });

  it('marks with one finger only', async () => {
    serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();

    fireEvent.pointerDown(place(), { button: 0, clientX: 100, pointerId: 1 });
    fireEvent.pointerMove(place(), { clientX: 250, pointerId: 1 });
    fireEvent.pointerDown(place(), { button: 0, clientX: 700, pointerId: 2 });
    fireEvent.pointerMove(place(), { clientX: 800, pointerId: 2 });
    await act(async () => fireEvent.pointerUp(place(), { clientX: 800, pointerId: 2 }));
    expect(router.state.location.search).toEqual({});
    fireEvent.pointerMove(place(), { clientX: 300, pointerId: 1 });
    await act(async () => fireEvent.pointerUp(place(), { clientX: 300, pointerId: 1 }));
    expect(router.state.location.search).toMatchObject({ part: '0.10000-0.30000' });
  });

  it('does not take a click with a small move for a drag, also when zoomed in', async () => {
    serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}?part=0.10000-0.18000`);
    await marked();
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Zoom' })));

    // One place is wider here than the move, which goes from one to the next.
    fireEvent.pointerDown(place(), { button: 0, clientX: 501, pointerId: 1 });
    fireEvent.pointerMove(place(), { clientX: 504, pointerId: 1 });
    await act(async () => fireEvent.pointerUp(place(), { clientX: 504, pointerId: 1 }));
    expect(await marked()).toBe('200 to 360 m');
    expect(router.state.location.search).toMatchObject({ part: '0.10000-0.18000' });
  });

  it('drags an edge of the marked part, also past the other one', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?part=0.10000-0.20000`);
    await marked();

    fireEvent.pointerDown(place(), { button: 0, clientX: 201, pointerId: 1 });
    fireEvent.pointerMove(place(), { clientX: 300, pointerId: 1 });
    expect(await marked()).toBe('200 to 600 m');
    fireEvent.pointerMove(place(), { clientX: 50, pointerId: 1 });
    expect(await marked()).toBe('100 to 200 m');
  });

  describe('has a track map', () => {
    /** Round, 200 m from its middle. On screen that is 224 pixels. */
    const channels = (place: number) => ({
      worldPositionX: 200 * Math.cos(2 * Math.PI * place),
      worldPositionZ: 200 * Math.sin(2 * Math.PI * place),
    });
    const at = (place: number) => ({
      clientX: 500 + 224 * Math.cos(2 * Math.PI * place),
      clientY: 250 - 224 * Math.sin(2 * Math.PI * place),
      pointerId: 1,
    });
    const colour = () => screen.findByLabelText<HTMLSelectElement>('Colour of the track map');
    const canvas = async () => {
      await colour();
      return waitFor(() => {
        const found = document.querySelector('.track-map canvas');
        expect(found).not.toBeNull();
        return found!;
      });
    };
    beforeEach(() => {
      vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(500);
    });

    it('of a lap from another session, that shares the cursor and the marked part', async () => {
      serve({
        [HERE]: { ...SESSION, mapFrom: THERE },
        [THERE]: { ...SESSION, channels },
      });
      const { router } = await renderApp(`/sessions/${HERE}`);
      await marked();
      const map = await canvas();

      fireEvent.pointerMove(map, at(0.25));
      expect(place().getAttribute('aria-valuetext')).toContain('500 m');
      fireEvent.pointerMove(map, { clientX: 500, clientY: 250 });
      expect(place().getAttribute('aria-valuetext')).not.toContain('500 m');

      fireEvent.pointerDown(map, { button: 0, ...at(0.1) });
      for (const next of [0.15, 0.2, 0.25]) {
        fireEvent.pointerMove(map, at(next));
      }
      // Another finger changes nothing.
      const second = { ...at(0.6), button: 0, pointerId: 2 };
      fireEvent.pointerDown(map, second);
      fireEvent.pointerMove(map, second);
      fireEvent.pointerUp(map, second);
      // Over to the other side is not further along the lap.
      fireEvent.pointerMove(map, at(0.75));
      await act(async () => fireEvent.pointerUp(map, at(0.75)));
      const { part } = router.state.location.search as { part: string };
      const [from, to] = part.split('-').map(Number);
      expect(from).toBeCloseTo(0.1);
      expect(to).toBeLessThan(0.34);
    });

    it('with a choice of what it shows, in the address', async () => {
      serve({ [HERE]: { ...SESSION, channels, mapFrom: HERE } });
      const { router } = await renderApp(`/sessions/${HERE}`);
      await waitFor(async () => expect((await colour()).value).toBe('time'));

      await act(async () => fireEvent.change(await colour(), { target: { value: 'pedals' } }));
      expect(router.state.location.search).toEqual({ map: 'pedals' });
      expect((await colour()).closest('.track-map')!.textContent).toContain('Throttle');
      await act(async () => fireEvent.change(await colour(), { target: { value: 'time' } }));
      expect(router.state.location.search).toEqual({});
    });

    it('that can be marked from the line and back', async () => {
      serve({ [HERE]: { ...SESSION, channels, mapFrom: HERE } });
      const { router } = await renderApp(`/sessions/${HERE}`);
      await marked();
      const map = await canvas();

      fireEvent.pointerDown(map, { button: 0, ...at(0) });
      for (const next of [0.96, 0.92, 0.9]) {
        fireEvent.pointerMove(map, at(next));
      }
      await act(async () => fireEvent.pointerUp(map, at(0.9)));
      expect(router.state.location.search).toMatchObject({ part: '0.90000-1.00000' });
    });

    it('that is held by a finger on the track, while beside it the page moves', async () => {
      serve({ [HERE]: { ...SESSION, channels, mapFrom: HERE } });
      await renderApp(`/sessions/${HERE}`);
      const map = await canvas();

      // False when it was held.
      expect(fireEvent.touchStart(map, { touches: [at(0.25)] })).toBe(false);
      expect(fireEvent.touchStart(map, { touches: [{ clientX: 500, clientY: 250 }] })).toBe(true);
    });

    it('that changes nothing that was asked for while the reference is loading', async () => {
      serve({ [HERE]: { ...SESSION, channels, mapFrom: HERE }, [THERE]: SESSION });
      const answer = vi.mocked(fetch).getMockImplementation()!;
      let release = () => {};
      const held = new Promise<void>((resolve) => (release = resolve));
      vi.mocked(fetch).mockImplementation(async (input, init) => {
        if ((input as string).includes(THERE)) {
          await held;
        }
        return answer(input, init);
      });
      const { router } = await renderApp(
        `/sessions/${HERE}?lap=1&ref=3&refSession=${THERE}&map=gear`,
      );
      const map = await canvas();

      await act(async () => fireEvent.change(await colour(), { target: { value: 'speed' } }));
      fireEvent.pointerDown(map, { button: 0, ...at(0.1) });
      fireEvent.pointerMove(map, at(0.15));
      await act(async () => fireEvent.pointerUp(map, at(0.15)));
      expect(router.state.location.search).toMatchObject({ ref: 3, map: 'speed' });

      await act(async () => release());
      await waitFor(() => expect(referenceSelect().value).toContain('3'));
      await waitFor(async () =>
        expect(within(await colour()).getByText('Time lost')).toBeDefined(),
      );
      expect((await colour()).value).toBe('speed');
    });

    it('or says that there is none', async () => {
      serve({ [HERE]: SESSION });
      await renderApp(`/sessions/${HERE}`);
      expect((await screen.findByText('Track map')).parentElement!.textContent).toContain(
        'Not recorded',
      );
    });

    it.each([503, 404])('that can be asked for again after a %i', async (status) => {
      let isDown = true;
      serve({ [HERE]: { ...SESSION, channels, mapFrom: HERE } }, (_laps, asked) =>
        isDown && asked.includes('worldPositionX') ? { status, detail: 'Down.' } : null,
      );
      await renderApp(`/sessions/${HERE}`);
      expect(await screen.findByText('Could not be loaded')).toBeDefined();
      isDown = false;
      await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
      expect(await canvas()).toBeDefined();
    });
  });

  it('does all of it with the keyboard too', async () => {
    serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}?part=0.10000-0.20000`);
    await marked();
    const press = (key: string, options = {}) => fireEvent.keyDown(place(), { key, ...options });

    press('ArrowRight');
    expect(place().getAttribute('aria-valuetext')).toMatch(/^410 m, [+\u2212]\d\.\d{3} seconds$/);

    // Away from the ends of the part, so this starts a new one.
    press('ArrowRight', { shiftKey: true, ctrlKey: true });
    press('ArrowRight', { shiftKey: true });
    expect(await marked()).toBe('410 to 500 m');
    await act(async () => fireEvent.keyUp(place(), { key: 'Shift' }));
    expect(router.state.location.search).toMatchObject({ part: '0.20500-0.25000' });

    press('Enter');
    expect(await screen.findByRole('button', { name: 'Whole lap' })).toBeDefined();
    press('Escape');
    expect(await screen.findByRole('button', { name: 'Zoom' })).toBeDefined();
  });

  it('shows another set of traces, and only loads that for the laps on screen', async () => {
    const requests = serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();
    expect(requests.some((url) => url.includes('tyrePressure'))).toBe(false);
    const before = requests.length;

    await show('tyres');

    await waitFor(() => expect(screen.getByText(/^Not recorded:/)).toBeDefined());
    expect(router.state.location.search).toEqual({ traces: 'tyres' });
    const asked = requests.slice(before).map((url) => new URLSearchParams(url.split('?')[1]));
    expect(asked.map((search) => search.get('lap'))).toEqual(['3,2']);
    expect(asked[0]!.get('channels')).toContain('tyrePressureFl');
    expect(asked[0]!.get('channels')).not.toContain('throttle');
    // The recording has none of it, which is said once for the four wheels.
    expect(traces()).toEqual(['Time lost', 'Speed']);
    expect(screen.getByText('Not recorded: Tyre temperature, Tyre pressure')).toBeDefined();
    expect(await marked()).toMatch(/m$/);

    await show('driving');
    expect(router.state.location.search).toEqual({});
    expect(traces()).toEqual(['Time lost', 'Speed', 'Brake', 'Throttle', 'Steering', 'Gear']);
  });

  it('does not load a lap again that was on screen before', async () => {
    const requests = serve({ [HERE]: SESSION });
    const { router } = await renderApp(`/sessions/${HERE}?traces=tyres&lap=3&ref=2`);
    const loaded = (channel: string) => requests.filter((url) => url.includes(channel)).length;
    const choose = async (lap: string) => {
      await act(async () => fireEvent.change(lapSelect(), { target: { value: lap } }));
      await waitFor(() => expect(lapSelect().value).toBe(lap));
      await act(() => new Promise((resolve) => setTimeout(resolve, 20)));
    };
    await marked();

    await choose('1');
    expect(loaded('tyrePressureFl')).toBe(2);
    await choose('3');
    await choose('1');
    expect(loaded('tyrePressureFl')).toBe(2);

    await act(() => router.navigate({ to: '.', search: { tab: 'histograms', lap: 3, ref: 2 } }));
    await screen.findByRole('region', { name: 'Damper speed' });
    await choose('1');
    const before = requests.length;
    await choose('3');
    expect(screen.queryByText('Loading laps…')).toBeNull();
    expect(requests).toHaveLength(before);
  });

  it('says what was calculated', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?traces=only-forwardG`);

    expect(await screen.findByText('g, calculated')).toBeDefined();
    expect(traces()).toEqual(['Time lost', 'Forward G']);
  });

  it('shows the first set when a link names one that does not exist', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?traces=nonsense`);

    await marked();
    expect(screen.getByLabelText<HTMLSelectElement>('Traces').value).toBe('driving');
  });

  it('keeps the comparison when a set could not be loaded, and can try again', async () => {
    let down = true;
    serve({ [HERE]: SESSION }, (_laps, channels) =>
      down && channels.includes('accelerationLongitudinal')
        ? { status: 503, detail: 'Down.' }
        : null,
    );
    await renderApp(`/sessions/${HERE}?traces=braking`);

    expect(await screen.findByText('These traces could not be loaded.')).toBeDefined();
    expect(await marked()).toMatch(/m$/);
    expect(traces()).toContain('Brake');

    down = false;
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    expect(await screen.findByText('g, calculated')).toBeDefined();
    expect(screen.queryByText('These traces could not be loaded.')).toBeNull();
  });

  it('reads a set from the session each lap is from, and names only what neither has', async () => {
    const requests = serve({
      [HERE]: SESSION,
      [THERE]: { ...SESSION, channels: () => ({ tyrePressureFl: 180 }) },
    });
    await renderApp(`/sessions/${HERE}?refSession=${THERE}&traces=tyres`);

    expect(
      await screen.findByText(
        'Not recorded: Tyre temperature, Pressure FR, Pressure RL, Pressure RR',
      ),
    ).toBeDefined();
    expect(traces()).toEqual(['Time lost', 'Speed', 'Pressure FL']);
    const from = requests
      .filter((url) => url.includes('tyrePressureFl'))
      .map((url) => /recordings\/([^/]+)/.exec(url)![1]);
    expect(from.sort()).toEqual([HERE, THERE]);
  });

  it('does not call anything missing when the other session could not be loaded', async () => {
    const requests = serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${HERE}?refSession=${THERE}&traces=tyres`);

    expect(
      await screen.findByText('The session of the reference could not be loaded.'),
    ).toBeDefined();
    await waitFor(() => expect(requests.some((url) => url.includes('tyrePressureFl'))).toBe(true));
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)));
    expect(screen.queryByText(/^Not recorded:/)).toBeNull();
    expect(traces()).toContain('Pressure FL');
  });

  it('does not call anything missing before it has seen both laps', async () => {
    serve(
      { [HERE]: SESSION, [THERE]: { ...SESSION, channels: () => ({ tyrePressureFl: 180 }) } },
      (_laps, channels, session) =>
        session === THERE && channels.includes('tyrePressureFl')
          ? { status: 503, detail: 'Down.' }
          : null,
    );
    await renderApp(`/sessions/${HERE}?refSession=${THERE}&traces=tyres`);

    expect(await screen.findByText('These traces could not be loaded.')).toBeDefined();
    expect(screen.queryByText(/^Not recorded:/)).toBeNull();
    expect(traces()).toHaveLength(10);
  });

  it('does not offer to try again what was refused', async () => {
    serve({ [HERE]: SESSION }, (_laps, channels) =>
      channels.includes('tyrePressureFl') ? { status: 400, detail: 'Too many samples.' } : null,
    );
    await renderApp(`/sessions/${HERE}?traces=tyres`);

    expect(await screen.findByText('Too many samples.')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  });

  describe('corner by corner', () => {
    /** Brakes at a quarter and at 0.4 of the lap, so lap 3 loses its time in the second corner. */
    const braking = (place: number) => ({
      brake: (place > 0.25 && place < 0.3) || (place > 0.4 && place < 0.43) ? 1 : 0,
    });
    const table = () => screen.findByRole('grid', { name: 'Corners' });

    it('shows every lap against the best in each corner', async () => {
      serve({ [HERE]: { ...SESSION, channels: braking } });
      await renderApp(`/sessions/${HERE}?tab=corners`);

      const rows = within(await table()).getAllByRole('row');
      expect(rows.slice(1).map((row) => row.querySelector('th')!.textContent.trim())).toEqual([
        'Line',
        '1 470 m',
        '2 770 m',
        'Lap',
      ]);
      expect(screen.getByRole('button', { name: 'Lap 3, corner 2, +0.30' })).toBeDefined();
      expect(screen.getByRole('button', { name: 'Lap 2, whole lap, Best' })).toBeDefined();
      await expectAccessible();
    });

    it('loads the chosen laps first while the recording goes on, or the last could be old', async () => {
      const requests = serve({ [HERE]: { ...SESSION, channels: braking, goesOn: true } });
      await renderApp(`/sessions/${HERE}?tab=corners&lap=4&ref=2`);

      await table();
      const asked = requests
        .filter((url) => url.includes('lap='))
        .map((url) => new URLSearchParams(url.split('?')[1]));
      expect(asked[0]!.get('lap')).toMatch(/^4,2,/);
      expect(asked[0]!.get('channels')).toContain('brake');
    });

    it('has no old times when a lap that has grown can not be loaded again', async () => {
      serve({ [HERE]: { ...SESSION, channels: braking } });
      const asked = (url: string) => {
        const query = new URLSearchParams(url.split('?')[1]);
        return { laps: query.get('lap'), channels: query.get('channels')?.split(',') ?? [] };
      };
      // Lap 4 had not come to the first corner yet when it was timed.
      const answer = vi.mocked(fetch).getMockImplementation()!;
      vi.mocked(fetch).mockImplementation(async (input, init) => {
        const response = await answer(input, init);
        const { laps, channels } = asked(input as string);
        if (laps !== '4' || channels.length !== 2) {
          return response;
        }

        const body = (await response.json()) as { laps: StoredLapSamples[] };
        const lap = body.laps[0]!;
        const channelsThen = Object.fromEntries(
          Object.entries(lap.channels).map(([name, values]) => [name, values.slice(0, 500)]),
        );
        const then = { ...lap, sampleCount: 500, channels: channelsThen };
        return new Response(JSON.stringify({ ...body, laps: [then] }));
      });
      const repair = breakDown((url) => {
        const { laps, channels } = asked(url);
        return laps === '4' && channels.includes('simulationTime') && channels.length > 2;
      });
      await renderApp(`/sessions/${HERE}?tab=corners`);

      expect(await screen.findByText('The laps could not be loaded.')).toBeDefined();
      expect(screen.queryByRole('grid', { name: 'Corners' })).toBeNull();

      repair();
      fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
      await table();
      expect(screen.getByRole('button', { name: /^Lap 4, corner 1, \+0\.\d+$/ })).toBeDefined();
      expect(screen.queryByText('The laps could not be loaded.')).toBeNull();
    });

    it('is one stop for Tab, and the arrows, Home and End go on from there', async () => {
      serve({ [HERE]: { ...SESSION, channels: braking } });
      await renderApp(`/sessions/${HERE}?tab=corners`);
      const cells = within(await table()).getAllByRole('button');
      expect(cells.filter(({ tabIndex }) => tabIndex === 0)).toHaveLength(1);
      const press = (key: string, more = {}) => {
        const isLeftAlone = fireEvent.keyDown(document.activeElement!, { key, ...more });
        return [document.activeElement!.getAttribute('aria-label'), isLeftAlone];
      };

      act(() => screen.getByRole('button', { name: 'Lap 2, corner 2, Best' }).focus());
      expect(press('End')).toEqual(['Lap 3, corner 2, +0.30', false]);
      expect(press('Home')[0]).toBe('Lap 2, corner 2, Best');
      expect(press('ArrowUp')[0]).toMatch(/^Lap 2, corner 1/);
      // Back to the page before.
      expect(press('ArrowRight', { altKey: true })[1]).toBe(true);
    });

    it('opens the lap there, against the one that was best', async () => {
      const requests = serve({ [HERE]: { ...SESSION, channels: braking } });
      const { router } = await renderApp(`/sessions/${HERE}?tab=corners&ref=1`);
      await table();
      const samples = () => requests.filter((url) => url.includes('channels='));
      const before = samples().length;

      await act(async () =>
        fireEvent.click(screen.getByRole('button', { name: 'Lap 3, corner 2, +0.30' })),
      );

      expect(router.state.location.search).toMatchObject({ tab: 'laps', lap: 3, ref: 2 });
      expect(await marked()).toBe('770 to 2000 m');
      const time = within(screen.getByRole('table', { name: / m$/ })).getAllByRole('row')[1]!;
      expect(time.textContent).toContain('+0.300 s');
      // The laps were there already.
      expect(samples()).toHaveLength(before);
    });

    it('opens the best against the next best there, and a whole lap from end to end', async () => {
      serve({ [HERE]: { ...SESSION, channels: braking } });
      const { router } = await renderApp(`/sessions/${HERE}?tab=corners`);
      await table();
      await act(async () =>
        fireEvent.click(screen.getByRole('button', { name: 'Lap 2, corner 2, Best' })),
      );
      // Lap 3 loses 0.3 s there, and lap 1 twice that.
      expect(router.state.location.search).toMatchObject({ lap: 2, ref: 3 });

      await act(async () => fireEvent.click(screen.getByRole('link', { name: 'Corners' })));
      await table();
      await act(async () =>
        fireEvent.click(screen.getByRole('button', { name: 'Lap 3, whole lap, +0.30' })),
      );
      expect(router.state.location.search).toMatchObject({ lap: 3, ref: 2 });
      expect(await marked()).toBe('0 to 2000 m');
    });

    it('moves between the numbers with the arrow keys', async () => {
      serve({ [HERE]: { ...SESSION, channels: braking } });
      await renderApp(`/sessions/${HERE}?tab=corners`);
      await table();
      const press = (key: string) => fireEvent.keyDown(document.activeElement as Element, { key });
      const here = () => document.activeElement?.getAttribute('aria-label');

      act(() => screen.getByRole('button', { name: /^Lap 1, line/ }).focus());
      act(() => void press('ArrowRight'));
      expect(here()).toMatch(/^Lap 2, line/);
      act(() => void press('ArrowDown'));
      expect(here()).toMatch(/^Lap 2, corner 1/);
      act(() => void press('ArrowLeft'));
      expect(here()).toMatch(/^Lap 1, corner 1/);
      act(() => void press('ArrowLeft'));
      expect(here()).toMatch(/line to corner 1/);
      expect(document.querySelectorAll('.corners button[tabindex="0"]')).toHaveLength(1);
    });
  });

  it('compares with a lap of another session on the same layout', async () => {
    const requests = serve({
      [HERE]: SESSION,
      [THERE]: { type: 1, laps: [{ seconds: 42 }, { seconds: 39 }], finished: 2, sampled: [1, 2] },
    });
    const { router } = await renderApp(`/sessions/${HERE}`);
    await marked();
    await within(referenceSelect()).findByRole('option', { name: /^Qualifying/ });
    expect(requests.some((request) => request.includes('layoutId=layout'))).toBe(true);

    await act(async () => fireEvent.change(referenceSelect(), { target: { value: THERE } }));

    expect(await screen.findByRole('columnheader', { name: 'Qualifying lap 2' })).toBeDefined();
    expect(router.state.location.search).toEqual({ refSession: THERE });
    expect(screen.getByText('+1.300')).toBeDefined();

    await act(async () => fireEvent.change(referenceSelect(), { target: { value: 'own' } }));
    expect(await screen.findByRole('columnheader', { name: 'Lap 2' })).toBeDefined();
    expect(router.state.location.search).toEqual({});
  });

  it('names somebody else with the same name, who has another id', async () => {
    serve({
      [HERE]: { ...SESSION, driverId: 'one' },
      [THERE]: { ...SESSION, type: 1, driverId: 'two' },
    });
    await renderApp(`/sessions/${HERE}?refSession=${THERE}`);

    expect(await screen.findByRole('columnheader', { name: 'Ayrton lap 2' })).toBeDefined();
  });

  it('refuses a reference from another layout, and offers the way back', async () => {
    serve({ [HERE]: SESSION, [THERE]: { ...SESSION, layoutId: 'elsewhere' } });
    await renderApp(`/sessions/${HERE}?refSession=${THERE}`);

    expect(await screen.findByText('The reference is from another layout.')).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();

    await act(async () => fireEvent.change(referenceSelect(), { target: { value: 'own' } }));
    await marked();
    expect(referenceSelect().value).toBe('2');
    expect(screen.queryByText('The reference is from another layout.')).toBeNull();
  });

  it.each(['laps', 'histograms'])(
    'can try again on the tab %s when the session of the reference could not be loaded',
    async (tab) => {
      serve({ [HERE]: SESSION, [THERE]: SESSION });
      const restore = breakDown((url) => url.includes(THERE));
      await renderApp(`/sessions/${HERE}?tab=${tab}&refSession=${THERE}`);
      const problem = 'The session of the reference could not be loaded.';
      expect(await screen.findByText(problem)).toBeDefined();

      restore();
      await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
      await waitFor(() => expect(referenceSelect().value).toBe('2'));
      expect(screen.queryByText(problem)).toBeNull();
    },
  );

  it('shows a lap alone when there is nothing to compare it with', async () => {
    serve({ [HERE]: { ...SESSION, laps: DRIVEN.slice(0, 1), finished: 1, sampled: [1] } });
    await renderApp(`/sessions/${HERE}`);

    await waitFor(() => expect(traces()).toContain('Speed'));
    expect(traces()).not.toContain('Time lost');
    expect(referenceSelect().selectedOptions[0]!.textContent).toBe('None');
  });

  it('says so when a session has no telemetry', async () => {
    serve({ [HERE]: { ...SESSION, sampled: [] } });
    await renderApp(`/sessions/${HERE}`);

    expect(screen.getByText('No telemetry stored')).toBeDefined();
  });

  it('says why a lap was refused, and still shows the others', async () => {
    const detail = 'Lap 4 holds 41000 samples.';
    serve({ [HERE]: SESSION }, (laps) => (laps.includes(4) ? { status: 400, detail } : null));
    await renderApp(`/sessions/${HERE}?lap=4`);

    expect(await screen.findByText(detail)).toBeDefined();
    expect(screen.getByText('Cannot be compared')).toBeDefined();

    await act(async () => fireEvent.click(screen.getByRole('button', { name: /^Lap 3,/ })));
    await marked();
    expect(screen.queryByText(detail)).toBeNull();
    expect(losses().getAllByRole('button')).toHaveLength(1);
  });

  it('can try again after the service was down', async () => {
    let down = true;
    serve({ [HERE]: SESSION }, () => (down ? { status: 503, detail: 'Down.' } : null));
    await renderApp(`/sessions/${HERE}`);
    expect(await screen.findByText('The laps could not be loaded.')).toBeDefined();

    down = false;
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
    await marked();
    expect(screen.queryByText('The laps could not be loaded.')).toBeNull();
  });
});

describe('a stored session that cannot be shown', () => {
  afterEach(() => vi.restoreAllMocks());

  it('can be tried again when the service was down', async () => {
    serve({ [HERE]: SESSION });
    const restore = breakDown(() => true);
    await renderApp(`/sessions/${HERE}`);
    expect(
      await screen.findByRole('heading', { name: 'The session could not be shown' }),
    ).toBeDefined();
    expect(screen.getByRole('link', { name: 'Sessions' })).toBeDefined();

    restore();
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    await marked();
  });

  it('is not there', async () => {
    serve({ [HERE]: SESSION });
    await renderApp(`/sessions/${THERE}`);
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeDefined();
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull();
  });
});
