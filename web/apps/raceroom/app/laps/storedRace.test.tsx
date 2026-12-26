import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { act, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CarTiming, StoredLap } from '@race-intelligence/shared/history/contracts.ts';
import { stubFetch, type FetchStub } from '@race-intelligence/shared/testing/stubFetch.ts';
import { renderApp } from '../testing/renderApp';

const ID = '11111111-1111-1111-1111-111111111111';
const PATH = `/api/v1/recordings/${ID}`;
/** Of the session, for everybody in it has the same. */
const TIMING = `/api/v1/sessions/${ID}/timing`;

const car = (
  entryNumber: number,
  displayName: string,
  seconds: readonly number[],
  rest: Partial<CarTiming> = {},
): CarTiming => ({
  entryNumber,
  driverId: `id of ${displayName}`,
  displayName,
  isComputer: false,
  recordingIds: [],
  finishStatus: 1,
  position: entryNumber,
  gridPosition: 3 - entryNumber,
  completedLaps: seconds.length,
  pitVisits: [],
  laps: seconds.map((time, i) => ({
    lapNumber: i + 1,
    crossedAt: seconds.slice(0, i + 1).reduce((sum, lap) => sum + lap, 0),
    lapTimeMs: time * 1000,
    sectorMs: [time * 250, time * 500, time * 1000],
    position: entryNumber,
    isValid: true,
  })),
  ...rest,
});

const FIELD = [
  car(1, 'Ada Ash', [91, 90, 89.5]),
  car(2, 'Ben Blue', [92, 91, 90], {
    recordingIds: ['33333333-3333-3333-3333-333333333333', ID],
    pitVisits: [
      { inLap: 1, outLap: 2, seconds: 24.5, stopped: true },
      { inLap: 2, outLap: 2, seconds: 12, stopped: false },
    ],
  }),
];

const OWN: readonly StoredLap[] = [
  { lapNumber: 1, lapTimeMs: 95_000, isValid: true },
  { lapNumber: 2, lapTimeMs: 93_000, isValid: false },
];

let reads: FetchStub;
const serve = (timing: { body: unknown; status?: number }, sessionType = 2, sampled = [1]) => {
  reads = stubFetch({
    [`/api/v1/sessions/${ID}`]: {
      body: {
        sessionId: ID,
        startedAtUtc: '2026-08-24T18:15:00Z',
        trackName: 'Suzuka',
        sessionType,
        recordings: [
          {
            recordingId: ID,
            entryNumber: 2,
            startedAtUtc: '2026-08-24T18:15:00Z',
            driverId: 'id of Ben Blue',
            driverName: 'Ben Blue',
            driverMismatch: false,
            lapCount: 2,
            hasTelemetry: sampled.length > 0,
          },
        ],
      },
    },
    [`${PATH}/laps`]: { body: OWN },
    [`${PATH}/telemetry/laps`]: { body: sampled },
    [TIMING]: timing,
  });
};

const chart = (name: string) => within(screen.getByRole('region', { name }));
const rowsOf = (name: string) =>
  chart(name)
    .getAllByRole('row')
    .slice(1)
    .map((row) => [...row.querySelectorAll('th, td')].map((cell) => cell.textContent));

describe('a stored race', () => {
  beforeEach(() => vi.stubGlobal('innerWidth', 1920));
  afterEach(() => {
    vi.unstubAllGlobals();
    reads.restore();
  });

  it('shows the result, and the driver whose telemetry it is', async () => {
    serve({ body: FIELD });
    await renderApp(`/sessions/${ID}?tab=race`);

    await screen.findByRole('region', { name: 'Result' });
    expect(rowsOf('Result')).toEqual([
      ['1', 'Ada Ash', '', '2', '3', '0', '1:29.500 best'],
      ['2', 'Ben Blue, with telemetry', '2.5', '1', '3', '1', '1:30.000'],
    ]);
    expect(rowsOf('Stints')).toEqual([
      ['Ada Ash', '3 laps 1:29.750', ''],
      ['Ben Blue', '1 laps2 laps 1:30.000', '37 s'],
    ]);
    expect(screen.getByLabelText<HTMLSelectElement>('Driver').value).toBe('2');
    await expectAccessible();
  });

  it('marks a driver who is not a player', async () => {
    serve({ body: [FIELD[1], { ...FIELD[0], isComputer: true }] });
    await renderApp(`/sessions/${ID}?tab=race`);

    await screen.findByRole('region', { name: 'Result' });
    expect(rowsOf('Result').map(([, driver]) => driver)).toEqual([
      'Ada AshAI, driven by the game',
      'Ben Blue, with telemetry',
    ]);
  });

  it('shows the driver that is clicked on, in every tab', async () => {
    serve({ body: FIELD });
    const { router } = await renderApp(`/sessions/${ID}?tab=pace`);

    await screen.findByRole('region', { name: 'Laps and sectors' });
    expect(rowsOf('Laps and sectors')[0]).toEqual([
      'Possible',
      '1:30.000',
      '22.500',
      '22.500',
      '45.000',
      '',
      '',
    ]);
    expect(rowsOf('Laps and sectors').map((row) => row.at(-1))).toEqual([
      '',
      'In, 25 s',
      'Out, Drove through, 12 s',
      '',
    ]);
    await expectAccessible();

    fireEvent.click(chart('Best sectors').getByText('Ada Ash'));
    await vi.waitFor(() => expect(rowsOf('Laps and sectors')[0]![1]).toBe('1:29.500'));
    expect(router.state.location.search).toEqual({ tab: 'pace', driver: 1 });
  });

  it('asks for the timing once, whatever is shown', async () => {
    serve({ body: FIELD }, 2, []);
    await renderApp(`/sessions/${ID}`);

    expect(screen.getByText('No telemetry stored')).toBeDefined();
    const asked = () => reads.requested.filter((url) => url.endsWith('/timing')).length;
    fireEvent.click(screen.getByRole('link', { name: 'Race' }));
    await screen.findByRole('region', { name: 'Result' });
    expect(asked()).toBe(1);
  });

  it('never shows somebody else for a driver who is not in the timing', async () => {
    serve({ body: [FIELD[0], car(3, 'Cy Cole', [93, 92, 91])] });
    await renderApp(`/sessions/${ID}?tab=pace`);

    await vi.waitFor(() => expect(chart('Best sectors').getByText('Cy Cole')).toBeDefined());
    expect(screen.getByLabelText<HTMLSelectElement>('Driver').value).toBe('2');
    expect(screen.getByRole('option', { name: /^Ben Blue/ })).toBeDefined();
    expect(rowsOf('Laps and sectors')).toEqual([
      ['1', '1:35.000 best', ''],
      ['2', '1:33.000', 'Not valid'],
    ]);
    expect(chart('Best sectors').queryByText('Ben Blue')).toBeNull();

    fireEvent.click(screen.getByRole('link', { name: 'Race' }));
    await screen.findByRole('region', { name: 'Result' });
    expect(chart('Gaps').getByText('This driver is not in the timing')).toBeDefined();
    expect(document.querySelector('[data-selected="true"]')).toBeNull();
  });

  it('tells a driver who is not in the timing from one with the same name', async () => {
    serve({ body: [car(3, 'Ben Blue', [93, 92, 91])] });
    await renderApp(`/sessions/${ID}?tab=pace`);

    await vi.waitFor(() => expect(chart('Best sectors').getByText('Ben Blue (2)')).toBeDefined());
    expect(
      within(screen.getByLabelText('Driver'))
        .getAllByRole('option')
        .map(({ textContent }) => textContent),
    ).toEqual(expect.arrayContaining([expect.stringMatching(/^Ben Blue(?! \(2\))/)]));
  });

  it('shows the own laps when the other cars were not saved', async () => {
    serve({ body: [] });
    await renderApp(`/sessions/${ID}?tab=pace`);

    await screen.findByRole('region', { name: 'Laps and sectors' });
    expect(rowsOf('Laps and sectors')).toEqual([
      ['1', '1:35.000 best', ''],
      ['2', '1:33.000', 'Not valid'],
    ]);
    expect(chart('Best sectors').getByText('The other cars were not saved')).toBeDefined();

    fireEvent.click(screen.getByRole('link', { name: 'Race' }));
    // Once for the whole tab.
    expect(await screen.findByText('The other cars were not saved')).toBeDefined();
    expect(screen.queryByRole('region', { name: 'Result' })).toBeNull();
  });

  it('has no Race tab for a session that is not one', async () => {
    serve({ body: FIELD }, 0);
    await renderApp(`/sessions/${ID}?tab=pace`);

    await screen.findByRole('region', { name: 'Best sectors' });
    expect(screen.queryByRole('link', { name: 'Race' })).toBeNull();
  });

  describe('in Edit', () => {
    const click = (name: string | RegExp) =>
      act(async () => fireEvent.click(screen.getByRole('button', { name })));
    const tabs = () =>
      within(screen.getByRole('navigation', { name: 'Tabs' }))
        .getAllByRole('link')
        .map(({ textContent }) => textContent);
    const panes = () =>
      screen.getAllByRole('region').map((region) => region.getAttribute('aria-label'));

    beforeEach(() => vi.stubGlobal('innerWidth', 1920));
    afterEach(() => {
      vi.unstubAllGlobals();
      localStorage.clear();
    });

    it('can be changed, and that is taken back', async () => {
      serve({ body: FIELD });
      await renderApp(`/sessions/${ID}?tab=race`);
      await screen.findByRole('region', { name: 'Result' });

      await click('Edit');
      await click('Remove: Stints');
      expect(panes()).toEqual(['Result', 'Positions', 'Gaps']);
      await click('Cancel');
      expect(panes()).toEqual(['Result', 'Positions', 'Gaps', 'Stints']);
    });

    it('leaves the pages that compare laps as they are', async () => {
      serve({ body: FIELD }, 2, []);
      await renderApp(`/sessions/${ID}?tab=laps`);
      await click('Edit');

      expect(screen.queryByRole('textbox', { name: 'Name of the tab' })).toBeNull();
      expect(screen.getByText('This tab can only be moved')).toBeDefined();
      for (const name of ['Copy', 'Delete', /^Bring back/]) {
        expect(screen.queryByRole('button', { name })).toBeNull();
      }

      await click('Move right');
      expect(tabs().slice(0, 2)).toEqual(['Corners', 'Laps']);
      await click('Done');
      expect(localStorage.getItem('layout:raceroom:stored:laps')).toBe(
        JSON.stringify({ order: 1.5, version: 1 }),
      );
    });

    it('keeps what was done to Race while there is none', async () => {
      const changed = JSON.stringify({ version: 1, name: 'Our race' });
      localStorage.setItem('layout:raceroom:stored:race', changed);
      serve({ body: FIELD }, 0);
      await renderApp(`/sessions/${ID}?tab=pace`);
      await screen.findByRole('region', { name: 'Best sectors' });

      expect(tabs()).not.toContain('Our race');
      expect(screen.queryByText(/cannot be read/)).toBeNull();
      // Past the one before it that can be seen.
      await click('Edit');
      await click('Move left');
      await click('Done');
      expect(tabs().slice(-3)).toEqual(['Pace', 'Scatter', 'Car']);
      expect(localStorage.getItem('layout:raceroom:stored:race')).toBe(changed);
    });

    it('gives an AI the charts of a stored session', async () => {
      const writeText = vi.fn(async (_text: string) => undefined);
      vi.stubGlobal(
        'navigator',
        Object.assign(Object.create(navigator), { clipboard: { writeText } }),
      );
      HTMLDialogElement.prototype.showModal = function () {
        this.open = true;
      };
      serve({ body: FIELD });
      await renderApp(`/sessions/${ID}?tab=laps`);
      await click('Edit');
      // Below the header and the tabs, on a page that has been scrolled.
      vi.stubGlobal('scrollY', 300);
      vi.spyOn(document.querySelector('.page__main')!, 'getBoundingClientRect').mockReturnValue(
        new DOMRect(0, -200, 1000, 2000),
      );
      await click('Share or import');
      await click('Copy for an AI');

      const [text] = writeText.mock.calls[0]!;
      for (const part of ['"raceroom/stored"', '`stints`', '`car-stints`', '`turbo`']) {
        expect(text).toContain(part);
      }
      // It is not one that an AI could change.
      expect(text).not.toContain('The tab I have now');
      expect(text).not.toContain('Ada Ash');
      expect(text).toContain(`992 x ${window.innerHeight - 104} pixels together`);
      expect(
        screen.getByRole<HTMLButtonElement>('button', { name: 'Save this tab' }).disabled,
      ).toBe(true);
    });
  });

  it('marks who is not a player where there is no result', async () => {
    serve({ body: [FIELD[1], { ...FIELD[0], isComputer: true }] }, 0);
    await renderApp(`/sessions/${ID}?tab=pace`);

    await screen.findByRole('region', { name: 'Best sectors' });
    expect(rowsOf('Best sectors').map(([driver]) => driver?.trim())).toEqual([
      'Ada AshAI, driven by the game',
      'Ben Blue',
    ]);
  });

  it('can try again when the timing could not be loaded', async () => {
    serve({ status: 500, body: {} });
    await renderApp(`/sessions/${ID}?tab=race`);
    const again = await screen.findByRole('button', { name: 'Try again' });
    reads.restore();
    serve({ body: FIELD });

    fireEvent.click(again);

    expect(await screen.findByRole('region', { name: 'Result' })).toBeDefined();
  });
});
