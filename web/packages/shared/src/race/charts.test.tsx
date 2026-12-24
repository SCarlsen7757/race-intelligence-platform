import { cleanup, render } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { Chart } from '../layout/catalogue';
import type { LiveConnection } from '../live/connection';
import { LiveStore } from '../live/store';
import { LiveContext } from '../live/useLive';
import { SimContext } from '../sim/sim';
import { simulateRace } from '../testing/simulatedRace';
import { testSim } from '../testing/testSim';
import { RACE_CHARTS } from './charts';
import { RaceSessionProvider } from './RaceSessionProvider';
import { RaceTracker } from './RaceTracker';
import { useRaceSession, type RaceSession } from './session';

const CARS = ['Ada Ash', 'Ben Blue', 'Cleo Cole'].map((key, i) => ({
  key,
  classId: 'fast',
  pace: 60 + i,
  grid: i + 1,
}));

const tracker = new RaceTracker();
const updates = [...simulateRace({ cars: CARS, until: 200 })];
const race = updates.map(({ snapshot }) => tracker.push(snapshot)).at(-1)!;
const rows = updates.at(-1)!.snapshot.drivers;

function Alone({ chart }: { chart: Chart<RaceSession> }) {
  const session = useRaceSession();
  const reason = chart.missing?.(session) ?? null;
  return reason === null ? <chart.Component /> : <p>{reason}</p>;
}

function show(
  chart: Chart<RaceSession>,
  { isRace = true, telemetry = false, selected = 'Ben Blue' } = {},
) {
  const { container } = render(
    <SimContext value={testSim()}>
      <LiveContext value={{ store: new LiveStore(), connection: {} as LiveConnection }}>
        <RaceSessionProvider
          rows={rows}
          race={race}
          state={null}
          end={isRace ? { laps: 10 } : null}
          isRace={isRace}
          selected={selected}
          telemetry={telemetry}
          stale={false}
          select={() => undefined}
        >
          <Alone chart={chart} />
        </RaceSessionProvider>
      </LiveContext>
    </SimContext>,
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
  },
);

describe('the charts', () => {
  it('have an id each', () => {
    expect(new Set(RACE_CHARTS.map(({ id }) => id)).size).toBe(RACE_CHARTS.length);
  });

  it('say why there is nothing to show', () => {
    const chart = (id: string) => RACE_CHARTS.find((it) => it.id === id)!;

    expect(show(chart('gaps'), { isRace: false })).toBe('Only in a race');
    expect(show(chart('running-lap'))).toBe('Needs a driver with a collector');
    expect(show(chart('laps-driven'))).toBe('No laps yet');
  });
});
