import { act, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chartsOf } from '@race-intelligence/shared/layout/pane.ts';
import {
  stubFetch,
  type FetchStub,
  type StubResponse,
} from '@race-intelligence/shared/testing/stubFetch.ts';
import { renderApp } from '../testing/renderApp';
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

let reads: FetchStub;
const serve = (trend: StubResponse, sampled = [1, 2, 3]) => {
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
    [`${PATH}/laps`]: {
      body: [
        { lapNumber: 1, lapTimeMs: 95_000, isValid: true },
        { lapNumber: 2, lapTimeMs: 93_000, isValid: false },
      ],
    },
    [`${PATH}/telemetry/laps`]: { body: sampled },
    [`${PATH}/operating-windows`]: { body: [] },
    [TREND]: trend,
  });
};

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
    expect(pane('Brake temperature').getByRole('region', { name: 'FL' }).textContent).toBe('FL520');
    expect(pane('Tyre wear').getByRole('region', { name: 'FL' }).textContent).toBe('FL18');
    expect(pane('Tyre wear').getByRole('region', { name: 'RR' }).textContent).toBe(
      'RRNot recorded',
    );
    expect(screen.getByRole('region', { name: 'Tyre grip' }).textContent).toContain('Not recorded');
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

  it('says once that there is no telemetry', async () => {
    serve({ body: BODY }, []);
    await renderApp(`/sessions/${ID}?tab=car`);

    expect(await screen.findByText('No telemetry stored')).toBeDefined();
    expect(reads.requested).not.toContain(TREND);
  });
});
