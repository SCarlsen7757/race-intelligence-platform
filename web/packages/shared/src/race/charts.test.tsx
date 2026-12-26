import { act, cleanup, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chartsFor, type Chart } from '../layout/catalogue';
import type { LiveConnection } from '../live/connection';
import type { LapRecord, TowerRow } from '../live/contracts';
import { LiveStore } from '../live/store';
import { LiveContext } from '../live/useLive';
import { SimBaseContext, SimContext } from '../sim/sim';
import { simulateRace } from '../testing/simulatedRace';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import type { SimDefinition } from '../sim/sim';
import { testSim } from '../testing/testSim';
import { chosenParts } from '../layout/parts';
import { liveCharts } from './charts';
import { carClasses } from './classes';
import { shortNames } from './names';
import { RaceSessionProvider } from './RaceSessionProvider';
import { RaceTracker, type RaceState } from './RaceTracker';
import { useRaceSession, type RaceSession } from './session';

/** Without anything of a simulator. */
const RACE_CHARTS = liveCharts(testSim());

const CARS = ['Ada Ash', 'Ben Blue', 'Cleo Cole'].map((key, i) => ({
  key,
  classId: 'fast',
  pace: 60 + i,
  grid: i + 1,
}));

const tracker = new RaceTracker();
const updates = [...simulateRace({ cars: CARS, until: 200 })];
const race = updates.map(({ snapshot }) => tracker.push(snapshot)).at(-1)!;
const rows = updates.at(-1)!.snapshot.drivers.map((row) => ({
  ...row,
  previousLapMs: 68_500,
  bestLapMs: 68_000,
}));

const connection = {
  subscribeLapHistory: () => undefined,
  unsubscribeLapHistory: () => undefined,
} as unknown as LiveConnection;

const LAPS: readonly LapRecord[] = [
  { lapNumber: 1, lapTimeMs: 69_000, sectorMs: [] },
  { lapNumber: 2, lapTimeMs: 68_000, sectorMs: [] },
  { lapNumber: 3, lapTimeMs: 67_000, sectorMs: [], valid: false },
];

/** With these laps by the chosen driver. */
function storeOf(driverKey: string, laps: readonly LapRecord[]) {
  const store = new LiveStore();
  store.apply({ type: 'lapHistory', roomId: 'r', driverKey, laps: [...laps], truncated: false });
  return store;
}

function Alone({ chart, chosen }: { chart: Chart<RaceSession>; chosen?: readonly string[] }) {
  const { missing, usual, Component } = chartsFor([chart], useRaceSession(), 'live').get(chart.id)!;
  return missing === null ? (
    <Component show={chosenParts(chart, chosen) ?? usual} />
  ) : (
    <p>{missing}</p>
  );
}

const field = { names: shortNames(rows), classes: carClasses(rows, () => undefined) };

function show(
  chart: Chart<RaceSession>,
  {
    isRace = true,
    telemetry = false,
    selected = 'Ben Blue',
    stale = false,
    flags = [],
    row = {},
    chosen,
    laps = [],
    classIds,
    sim = testSim(),
  }: {
    isRace?: boolean;
    telemetry?: boolean;
    selected?: string;
    stale?: boolean;
    flags?: RaceState['flags'];
    row?: Partial<TowerRow>;
    chosen?: readonly string[];
    laps?: readonly LapRecord[];
    /** Of each car, in the order of the race. */
    classIds?: readonly string[];
    sim?: SimDefinition;
  } = {},
) {
  const cars = rows.map((it, i) => ({
    ...it,
    ...row,
    ...(classIds !== undefined && { simCarClassId: classIds[i]!, positionInClass: 1 }),
  }));
  const { container } = render(
    <SimBaseContext value={sim}>
      <SimContext value={sim}>
        <LiveContext value={{ store: storeOf(selected, laps), connection }}>
          <RaceSessionProvider
            rows={cars}
            field={{ names: shortNames(cars), classes: carClasses(cars, sim.carClassGroup) }}
            race={{ ...race, flags }}
            state={null}
            end={isRace ? { laps: 10 } : null}
            isRace={isRace}
            selected={selected}
            telemetry={telemetry}
            stale={stale}
            select={() => undefined}
          >
            <Alone chart={chart} {...(chosen && { chosen })} />
          </RaceSessionProvider>
        </LiveContext>
      </SimContext>
    </SimBaseContext>,
  );

  return container.textContent;
}

describe.each(RACE_CHARTS)(
  '$name, with no other chart on the screen',
  (chart: Chart<RaceSession>) => {
    beforeEach(() => {
      vi.stubGlobal(
        'ResizeObserver',
        class {
          observe() {}
          disconnect() {}
        },
      );
    });

    afterEach(() => {
      cleanup();
      vi.unstubAllGlobals();
    });

    it.each([
      ['in a race', {}],
      ['outside one', { isRace: false }],
      ['with telemetry', { telemetry: true }],
      ['when the driver has left the timing', { selected: 'Dan Drum' }],
    ])('can be shown %s', (_name, session) => {
      expect(() => show(chart, session)).not.toThrow();
    });

    it('can be shown with any one of its parts', () => {
      for (const { id } of chart.parts ?? []) {
        for (const isRace of [true, false]) {
          // Nothing to show is said, and never left empty. No warnings is good news.
          const text = show(chart, { isRace, chosen: [id], laps: LAPS });
          expect(id === 'warnings' || text !== '').toBe(true);
          cleanup();
        }
      }
    });
  },
);

describe('the charts', () => {
  it('have an id each', () => {
    expect(new Set(RACE_CHARTS.map(({ id }) => id)).size).toBe(RACE_CHARTS.length);
  });

  it('have parts with an id each', () => {
    for (const { parts = [], usual = [] } of RACE_CHARTS) {
      const ids = parts.map(({ id }) => id);
      expect(new Set(ids).size).toBe(ids.length);
      for (const isRace of [true, false]) {
        expect(ids).toEqual(
          expect.arrayContaining([
            ...(typeof usual === 'function' ? usual({ isRace } as RaceSession) : usual),
          ]),
        );
      }
    }
  });

  it('say why there is nothing to show', () => {
    const chart = (id: string) => RACE_CHARTS.find((it) => it.id === id)!;

    expect(show(chart('gaps'), { isRace: false })).toBe('Only in a race');
    expect(show(chart('running-lap'))).toBe('Needs a driver with a collector');
    expect(show(chart('laps-driven'))).toBe('No laps yet');
  });
});

describe('the timing', () => {
  const timing = (session?: Parameters<typeof show>[1]) =>
    show(
      RACE_CHARTS.find(({ id }) => id === 'timing')!,
      session,
    );

  afterEach(cleanup);

  it('has the columns that were chosen, in that order, as far as the session has them', () => {
    const heads = (session: Parameters<typeof show>[1]) => {
      timing(session);
      const names = screen.getAllByRole('columnheader').map(({ textContent }) => textContent);
      const cells = screen.getAllByRole('row')[1]!.children.length;
      cleanup();
      expect(cells).toBe(names.length);
      return names.join(' ');
    };

    expect(heads({})).toBe('Pos Driver Leader Interval Stops Last Best');
    expect(heads({ isRace: false })).toBe('Pos Driver Behind Laps S1 S2 S3 Last Best');
    const chosen = ['best', 'driver', 'sectors', 'interval'];
    expect(heads({ chosen })).toBe('Best Driver S1 S2 S3 Interval');
    expect(heads({ chosen, isRace: false })).toBe('Best Driver S1 S2 S3');
  });

  it('counts the places of classes that are one', () => {
    const place = (id: string, sim: SimDefinition) => {
      const chart = RACE_CHARTS.find((it) => it.id === id)!;
      const text = show(chart, { classIds: ['20', '9', '30'], selected: 'Cleo Cole', sim });
      const classes = [...document.querySelectorAll('.timing__class')].map((it) => it.textContent);
      cleanup();
      return id === 'timing'
        ? classes.map((it) => it.replace(/\D+/g, ''))
        : /\d+ in class/.exec(text)?.[0];
    };
    const together = testSim({
      carClassGroup: (id) => (id === '9' ? undefined : { id: '20', name: 'GT', size: 2 }),
    });

    // As the game says.
    expect(place('timing', testSim())).toEqual(['1', '1', '1']);
    expect(place('timing', together)).toEqual(['1', '1', '2']);
    expect(place('figures', testSim())).toBe('1 in class');
    expect(place('figures', together)).toBe('2 in class');
  });

  it('marks who is not a player', () => {
    expect(timing()).not.toContain('AI');
    timing({ row: { isComputer: true } });
    expect(screen.getAllByTitle('Driven by the game')).toHaveLength(CARS.length);
  });

  it('strikes a lap through that did not count, and says so', () => {
    timing({ row: { previousLapValid: false } });
    expect(document.querySelectorAll('s')).toHaveLength(rows.length);
    expect(document.querySelector('s')?.textContent).toBe('1:08.500 not valid');
    cleanup();

    // Not reported is not the same as refused.
    timing();
    expect(document.querySelector('s')).toBeNull();
  });

  it('counts the stops, and says when the one that has to be made is done', () => {
    const stops = (row: Partial<TowerRow>) => {
      timing({ row });
      const column = screen
        .getAllByRole('columnheader')
        .findIndex(({ textContent }) => textContent === 'Stops');
      const said = screen.getAllByRole('row')[1]!.children[column]!.textContent;
      cleanup();
      return said;
    };

    expect(stops({ pitStopCount: 0, pitStopStatus: 0 })).toBe('');
    expect(stops({ pitStopCount: 2, pitStopStatus: -1 })).toBe('2');
    expect(stops({ pitStopCount: 1, pitStopStatus: 2 })).toBe('1, done');
    expect(timing({ isRace: false })).not.toContain('Stops');
  });
});

describe('the key figures', () => {
  const figures = (session: Parameters<typeof show>[1]) => {
    vi.stubGlobal(
      'ResizeObserver',
      class {
        observe() {}
        disconnect() {}
      },
    );
    show(
      RACE_CHARTS.find(({ id }) => id === 'figures')!,
      session,
    );
    const names = screen.queryAllByRole('term').map(({ textContent }) => textContent);
    const { textContent } = document.body;
    cleanup();
    vi.unstubAllGlobals();
    return names.length > 0 ? names : textContent;
  };

  it('are about the race or the laps, unless somebody chose others', () => {
    expect(figures({})).toEqual(['Position', 'Car ahead', 'Car behind', 'Laps left']);
    expect(figures({ isRace: false })).toEqual(['Position', 'Best lap', 'Last lap']);
    expect(figures({ chosen: ['last-lap', 'position'] })).toEqual(['Last lap', 'Position']);
    expect(figures({ chosen: ['ahead'], isRace: false })).toBe('Only in a race');
  });
});

describe('the laps of a driver', () => {
  it('have the columns that were chosen, with the same number of cells below them', () => {
    show(
      RACE_CHARTS.find(({ id }) => id === 'laps-driven')!,
      {
        laps: LAPS,
        chosen: ['pace', 'time', 'lap'],
      },
    );
    const rows = screen
      .getAllByRole('row')
      .map((row) => [...row.children].map(({ textContent }) => textContent));
    expect(rows).toEqual([
      ['Pace', 'Time', 'Lap'],
      ['', '1:07.000 not valid', '3'],
      ['0.0 % behind', '1:08.000 best', '2'],
      ['1.5 % behind', '1:09.000', '1'],
    ]);
  });
});

describe('the lap in progress', () => {
  it('has the rows that were chosen, in that order', async () => {
    vi.useFakeTimers();
    const [first, second, third] = driveTestLaps([
      { seconds: 60 },
      { seconds: 61 },
      { seconds: 62 },
    ]);
    const recorded = (lap: typeof first, before: typeof first, after: typeof first) => ({
      lap: lap!,
      before,
      after,
    });
    const store = new LiveStore();
    store.lapsFor = () => ({
      version: 1,
      running: recorded(second, first, third),
      best: { recorded: recorded(first, undefined, second), timeMs: 60_000 },
      completed: [],
      recent: { time: [], lapNumber: [], channels: {} },
    });
    const sim = testSim({ laps: TEST_LAPS });
    const chart = liveCharts(sim).find(({ id }) => id === 'running-lap')!;
    const names = async (chosen: readonly string[]) => {
      render(
        <SimBaseContext value={sim}>
          <SimContext value={sim}>
            <LiveContext value={{ store, connection }}>
              <RaceSessionProvider
                rows={rows}
                field={field}
                race={race}
                state={null}
                end={null}
                isRace={false}
                selected="Ben Blue"
                telemetry
                stale={false}
                select={() => undefined}
              >
                <Alone chart={chart} chosen={chosen} />
              </RaceSessionProvider>
            </LiveContext>
          </SimContext>
        </SimBaseContext>,
      );
      await act(async () => vi.advanceTimersByTime(200));
      const { textContent } = document.body;
      cleanup();
      return ['Time lost', 'Effort']
        .filter((name) => textContent.includes(name))
        .sort((a, b) => textContent.indexOf(a) - textContent.indexOf(b));
    };
    expect(await names(['delta', 'effort'])).toEqual(['Time lost', 'Effort']);
    expect(await names(['effort', 'delta'])).toEqual(['Effort', 'Time lost']);
    expect(await names(['effort'])).toEqual(['Effort']);
    vi.useRealTimers();
  });
});

describe('the pit board', () => {
  const board = (id: string, session?: Parameters<typeof show>[1]) =>
    show(
      RACE_CHARTS.find((chart) => chart.id === id)!,
      session,
    );

  afterEach(cleanup);

  it('has the same numbers as the key figures', () => {
    expect(board('board-position')).toBe('Position2of 3');
    expect(board('board-ahead')).toMatch(/^Car ahead\d+\.\dAda Ash/);
    expect(board('board-behind')).toMatch(/^Car behind\d+\.\dCleo Cole/);
    expect(board('board-laps-left')).toMatch(/^Laps left\d+of 10$/);
    expect(board('board-last-lap')).toBe('Last lap1:08.500+0.500 s on the best');
  });

  it('does not call a lap the best one when it did not count', () => {
    const last = (row: Partial<TowerRow>) => board('board-last-lap', { row });

    expect(last({ previousLapMs: 67_000, previousLapValid: false })).toBe(
      'Last lap1:07.000not valid',
    );
    expect(last({ previousLapMs: 67_000 })).toBe('Last lap1:07.000');
    expect(last({ previousLapMs: 68_000 })).toBe('Last lap1:08.000the best one');
  });

  it('says what only a race has', () => {
    expect(board('board-ahead', { isRace: false })).toBe('Only in a race');
  });

  it('names the sectors under yellow, and does not call one clear without news', () => {
    const flags = [
      { number: 1, flag: 'yellow', part: null },
      { number: 3, flag: 'green', part: null },
    ] as const;
    expect(board('board-warnings', { flags })).toBe('Flags and warningsYellow S1Green S3');
    expect(board('board-warnings', { flags, stale: true })).toBe('Flags and warningsYellow S1');
  });
});
