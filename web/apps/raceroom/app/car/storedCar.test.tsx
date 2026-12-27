import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { act, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chartsOf } from '@race-intelligence/shared/layout/pane.ts';
import {
  stubFetch,
  type FetchStub,
  type StubResponse,
} from '@race-intelligence/shared/testing/stubFetch.ts';
import { renderApp } from '../testing/renderApp';
import { FULL_THROTTLE, PRESSED } from '../laps/conditions';
import { HIGHEST } from './CarHistory';
import { STORED_CAR } from './storedCharts';
import { TREND_CHANNELS } from './storedSamples';

const ID = '11111111-1111-1111-1111-111111111111';
const PATH = `/api/v1/recordings/${ID}`;
const TREND = `${PATH}/telemetry/trend?channels=${TREND_CHANNELS.join(',')}&highest=${HIGHEST.join(',')}`;

/** Three laps, with four steps in each. */
const steps = Array.from({ length: 12 }, (_, i) => 1 + (i + 0.2) / 4);
const BODY = {
  lapNumbers: steps.map(Math.floor),
  channels: {
    trackPositionFraction: steps.map((at) => at % 1),
    fuelLeft: steps.map((at) => 32 - 2 * at),
    tyreWearFl: steps.map((at) => 0.1 * (at - 1)),
    brakeTempFl: steps.map((at) => (at % 1 < 0.5 ? 500 + 10 * Math.floor(at) : 200)),
  },
};

const DRIVING = [
  {
    lapNumber: 1,
    withPedals: 200,
    fullThrottle: 120,
    braking: 30,
    noPedals: 6,
    bothPedals: 0,
    gears: [0, 100, 300],
  },
  {
    lapNumber: 2,
    withPedals: 0,
    fullThrottle: 0,
    braking: 0,
    noPedals: 0,
    bothPedals: 0,
    gears: [10],
  },
];

let reads: FetchStub;
const LAPS = [
  { lapNumber: 1, lapTimeMs: 95_000, isValid: true },
  { lapNumber: 2, lapTimeMs: 93_000, isValid: false },
];
const serve = (trend: StubResponse, sampled = [1, 2, 3], laps = LAPS) => {
  reads = stubFetch({
    [`/api/v1/sessions/${ID}`]: {
      body: {
        sessionId: ID,
        startedAtUtc: '2026-08-24T18:15:00Z',
        trackName: 'Suzuka',
        sessionType: 2,
        recordings: [
          {
            recordingId: ID,
            entryNumber: 0,
            startedAtUtc: '2026-08-24T18:15:00Z',
            driverMismatch: false,
            lapCount: 2,
            hasTelemetry: true,
          },
        ],
      },
    },
    [`/api/v1/sessions/${ID}/timing`]: { body: [] },
    [`${PATH}/laps`]: { body: laps },
    [`${PATH}/telemetry/laps`]: { body: sampled },
    [`${PATH}/operating-windows`]: { body: [] },
    [`${PATH}/pedals-and-gears?pressed=${PRESSED}&full=${FULL_THROTTLE}`]: { body: DRIVING },
    [TREND]: trend,
  });
};

/** A tab that somebody has made, with these beside each other. */
const mine = (...charts: string[]) =>
  localStorage.setItem(
    'layout:raceroom:stored:mine',
    JSON.stringify({
      version: 1,
      name: 'Mine',
      order: 9,
      pane: { split: 'row', parts: charts.map((chart) => ({ size: 1, pane: { chart } })) },
    }),
  );

const pane = (name: string) => within(screen.getByRole('region', { name }));

describe('the Car tab of a stored session', () => {
  it('has only charts that exist in its tab', () => {
    const ids = STORED_CAR.charts.map(({ id }) => id);
    const used = STORED_CAR.tabs
      .flatMap(({ pane: tab }) => chartsOf(tab))
      .map(({ chart }) => chart);
    expect(ids).toEqual(expect.arrayContaining(used));
  });
});

describe('the car in a stored session', () => {
  beforeEach(() => vi.stubGlobal('innerWidth', 1920));
  afterEach(() => {
    vi.unstubAllGlobals();
    reads.restore();
    localStorage.clear();
  });

  it('shows how it was at the end of the last finished lap', async () => {
    serve({ body: BODY });
    await renderApp(`/sessions/${ID}?tab=car`);

    await screen.findByRole('region', { name: 'Fuel' });
    expect(screen.getByLabelText<HTMLSelectElement>('Lap').value).toBe('2');
    expect(pane('Fuel').getByText('26.4')).toBeDefined();
    expect(pane('Lap time').getByText('1:33.000').parentElement!.textContent).toBe(
      '1:33.000Not valid',
    );
    expect(pane('Fuel used').getByText('2.00')).toBeDefined();
    expect(pane('Brake temperature').getByRole('group', { name: 'FL' }).textContent).toBe('FL520');
    expect(pane('Tyre wear').getByRole('group', { name: 'FL' }).textContent).toBe('FL18');
    expect(pane('Tyre wear').getByRole('group', { name: 'RR' }).textContent).toBe('RRNot recorded');
    expect(screen.getByRole('region', { name: 'Tyre grip' }).textContent).toContain('Not recorded');
    // The first lap is from the grid, and the second is not valid. What fuel costs can still be changed.
    expect(pane('Stint pace').getByText('No valid lap with its fuel recorded')).toBeDefined();
    expect(pane('Stint pace').getByLabelText(/^Fuel/)).toBeDefined();
    await expectAccessible();
  });

  it('shows the lap that is chosen, which is in the address', async () => {
    serve({ body: BODY });
    const { router } = await renderApp(`/sessions/${ID}?tab=car`);
    await screen.findByRole('region', { name: 'Fuel' });

    await act(async () =>
      fireEvent.change(screen.getByLabelText('Lap'), { target: { value: '1' } }),
    );
    expect(pane('Fuel').getByText('28.4')).toBeDefined();
    expect(router.state.location.search).toMatchObject({ tab: 'car', lap: 1 });

    const canvas = screen.getByRole('region', { name: 'Fuel' }).querySelector('canvas')!;
    vi.spyOn(canvas, 'getBoundingClientRect').mockReturnValue(new DOMRect(100, 0, 300, 50));
    await act(async () => fireEvent.click(canvas, { clientX: 380 }));
    expect(router.state.location.search).toMatchObject({ lap: 3 });
    expect(reads.requested.filter((url) => url === TREND)).toHaveLength(1);
  });

  it('has the share of the pedals and gears on every lap, which can be chosen there', async () => {
    serve({ body: BODY });
    const { router } = await renderApp(`/sessions/${ID}?tab=car`);
    await screen.findByRole('region', { name: 'Fuel' });
    const table = pane('Pedals and gears');
    const row = (lap: string) => table.getByRole('button', { name: lap }).closest('tr')!;
    const values = (lap: string) =>
      [...row(lap).querySelectorAll('td')].map((cell) => cell.textContent);

    expect(values('1')).toEqual(['60', '15', '3', '0', '0', '25', '75']);
    // Neither pedal was recorded on this one.
    expect(values('2')).toEqual(['—', '—', '—', '—', '100', '0', '0']);
    expect(row('2').dataset.selected).toBe('true');
    expect(table.getByRole('button', { pressed: true }).textContent).toBe('2');

    await act(async () => fireEvent.click(table.getByRole('button', { name: '1' })));
    expect(router.state.location.search).toMatchObject({ lap: 1 });
    expect(row('1').dataset.selected).toBe('true');
    expect(table.getByRole('button', { pressed: true }).textContent).toBe('1');
  });

  it('has the pace of a stint, with what fuel is said to cost in the address', async () => {
    const at = Array.from({ length: 32 }, (_, i) => 1 + (i + 0.2) / 4);
    const numbers = [1, 2, 3, 4, 5, 6, 7, 8];
    const trend = {
      lapNumbers: at.map(Math.floor),
      channels: {
        trackPositionFraction: at.map((lap) => lap % 1),
        fuelLeft: at.map((lap) => 50 - 5 * lap),
      },
    };
    // Every lap takes 0.1 s more, and has 5 litres less.
    const laps = numbers.map((lap) => ({
      lapNumber: lap,
      lapTimeMs: 100_000 + 100 * lap,
      isValid: true,
    }));
    serve({ body: trend }, numbers, laps);
    const { router } = await renderApp(`/sessions/${ID}?tab=car&lap=3&settings=0`);
    await screen.findByRole('region', { name: 'Stint pace' });
    const values = () =>
      [...pane('Stint pace').getByRole('table').querySelectorAll('tbody > tr > *')].map(
        (cell) => cell.textContent,
      );
    const cost = pane('Stint pace').getByLabelText<HTMLInputElement>(/^Fuel/);
    const choose = (value: string) =>
      act(async () => fireEvent.change(cost, { target: { value } }));

    expect(cost.value).toBe('0');
    expect(pane('Stint pace').getByText('1:40.300')).toBeDefined();
    expect(values()).toEqual(['1 to 8', '1:40.500', '+0.10', '+0.10 to +0.10', '0.00']);

    await choose('0.2');
    expect(router.state.location.search).toMatchObject({ tab: 'car', lap: 3, settings: '0.2' });
    expect(values()[2]).toBe('+0.20');
    // 32.5 litres in the middle of lap 3.
    expect(pane('Stint pace').getByText('1:39.652')).toBeDefined();

    // Too much is not used, and says so until something else is chosen.
    await choose('2');
    expect(cost.getAttribute('aria-invalid')).toBe('true');
    expect(router.state.location.search).toMatchObject({ settings: '0.2' });
    await act(async () => fireEvent.blur(cost));
    expect(cost.value).toBe('0.2');

    // Left with something that is no number, which has no value.
    cost.value = '';
    await act(async () => fireEvent.blur(cost));
    expect(router.state.location.search).not.toHaveProperty('settings');
    expect(cost.value).toBe('0.15');
    await choose('0.2');

    // The usual one does not have to be in the address, and what is no cost counts as it.
    await choose('');
    expect(cost.value).toBe('');
    expect(router.state.location.search).not.toHaveProperty('settings');
    expect(values()[2]).toBe('+0.17');
    await act(async () => fireEvent.blur(cost));
    expect(cost.value).toBe('0.15');
    await expectAccessible();
  });

  it('has only the columns that are wanted, in that order', async () => {
    const show = async (...columns: string[]) => {
      localStorage.setItem(
        'layout:raceroom:stored:mine',
        JSON.stringify({
          version: 1,
          name: 'Mine',
          order: 9,
          pane: { chart: 'pedals-gears', show: columns },
        }),
      );
      serve({ body: BODY });
      const { unmount } = await renderApp(`/sessions/${ID}?tab=mine`);
      await vi.waitFor(() => expect(document.querySelector('.pedals-gears')).not.toBeNull());
      const rows = [...document.querySelectorAll('.pedals-gears tr')].map((row) =>
        [...row.children].map((cell) => cell.textContent),
      );
      unmount();
      reads.restore();
      return rows;
    };

    expect((await show('braking', 'fullThrottle')).slice(0, 2)).toEqual([
      ['Lap', 'Braking, %', 'Full throttle, %'],
      ['1', '15', '60'],
    ]);
    expect((await show('gears', 'noPedals')).slice(0, 3)).toEqual([
      ['Lap', 'Gear, %', 'No pedals, %'],
      ['1', '2', '3'],
      ['1', '0', '25', '75', '3'],
    ]);
  });

  it('is loaded once for all visits to its tabs, and again with the page', async () => {
    serve({ body: BODY });
    const asked = () => reads.requested.filter((url) => url === TREND);
    const { router, unmount } = await renderApp(`/sessions/${ID}?tab=car`);
    await screen.findByRole('region', { name: 'Fuel' });
    const show = (tab: string) =>
      act(async () => fireEvent.click(screen.getByRole('link', { name: tab })));

    await show('Pace');
    expect(screen.queryByRole('region', { name: 'Fuel' })).toBeNull();
    await show('Car');
    expect(pane('Fuel').getByText('26.4')).toBeDefined();
    expect(asked()).toHaveLength(1);

    await act(async () => router.invalidate());
    await screen.findByRole('region', { name: 'Fuel' });
    expect(asked()).toHaveLength(2);

    unmount();
    await renderApp(`/sessions/${ID}?tab=car`);
    await screen.findByRole('region', { name: 'Fuel' });
    expect(asked()).toHaveLength(3);
  });

  it('can try again when it could not be loaded', async () => {
    serve({ status: 503, body: { detail: 'Down.' } });
    await renderApp(`/sessions/${ID}?tab=car`);

    expect(await screen.findByText('The car could not be loaded.')).toBeDefined();
    reads.restore();
    serve({ body: BODY });
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Try again' })));
    expect(await screen.findByRole('region', { name: 'Fuel' })).toBeDefined();
  });

  it('is loaded for a tab that has a chart of it, whichever tab that is', async () => {
    mine('lap-times', 'fuel');
    serve({ body: BODY });
    await renderApp(`/sessions/${ID}?tab=pace`);
    await screen.findByRole('region', { name: 'Lap times' });
    expect(screen.queryByLabelText('Lap')).toBeNull();
    expect(reads.requested).not.toContain(TREND);

    // Nothing is on its way, so no chart in the list says that it is.
    HTMLDialogElement.prototype.showModal = function () {
      this.open = true;
    };
    HTMLDialogElement.prototype.close = function () {
      this.open = false;
      this.dispatchEvent(new Event('close'));
    };
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Edit' })));
    fireEvent.click(screen.getByRole('button', { name: 'Add a chart below: Lap times' }));
    expect(within(screen.getByRole('dialog')).getAllByText(/Fuel/).length).toBeGreaterThan(0);
    expect(within(screen.getByRole('dialog')).queryAllByText(/loading/i)).toHaveLength(0);
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Close' })));
    await act(async () => fireEvent.click(screen.getByRole('button', { name: 'Done' })));

    await act(async () => fireEvent.click(screen.getByRole('link', { name: 'Mine' })));
    await vi.waitFor(() => expect(pane('Fuel').getByText('26.4')).toBeDefined());
    expect(pane('Lap times').queryByText('Loading…')).toBeNull();
    expect(screen.getByLabelText<HTMLSelectElement>('Lap').value).toBe('2');
  });

  it('that cannot be loaded says so in its own pane', async () => {
    mine('lap-times', 'fuel');
    serve({ status: 503, body: { detail: 'Down.' } });
    await renderApp(`/sessions/${ID}?tab=mine`);

    await vi.waitFor(() =>
      expect(pane('Fuel').getByText('The car could not be loaded.')).toBeDefined(),
    );
    expect(pane('Lap times').queryByRole('button', { name: 'Try again' })).toBeNull();
    // Also in Edit, where nothing in a chart can be used.
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }));
    expect(pane('Fuel').getByRole('button', { name: 'Try again' }).closest('[inert]')).toBeNull();
    fireEvent.click(screen.getByRole('button', { name: 'Done' }));
    reads.restore();
    serve({ body: BODY });
    await act(async () => fireEvent.click(pane('Fuel').getByRole('button', { name: 'Try again' })));
    await vi.waitFor(() => expect(pane('Fuel').getByText('26.4')).toBeDefined());
  });

  it('that was never recorded says so in its own pane, and its parts can still be chosen', async () => {
    mine('lap-times', 'engine');
    serve({ body: BODY }, []);
    await renderApp(`/sessions/${ID}?tab=mine`);

    await vi.waitFor(() => expect(pane('Engine').getByText('No telemetry stored')).toBeDefined());
    HTMLDialogElement.prototype.showModal = function () {
      this.open = true;
    };
    fireEvent.click(screen.getByRole('button', { name: 'Edit' }));
    fireEvent.click(screen.getByRole('button', { name: 'Choose what to show: Engine' }));
    expect(screen.getByRole('checkbox', { name: /^Turbo/ })).toBeDefined();
    expect(reads.requested).not.toContain(TREND);
  });

  it('says once that there is no telemetry', async () => {
    serve({ body: BODY }, []);
    await renderApp(`/sessions/${ID}?tab=car`);

    expect(await screen.findByText('No telemetry stored')).toBeDefined();
    expect(reads.requested).not.toContain(TREND);
  });
});
