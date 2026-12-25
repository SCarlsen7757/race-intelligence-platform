import { LiveContext } from '@race-intelligence/shared/live/useLive.ts';
import type { LiveConnection } from '@race-intelligence/shared/live/connection.ts';
import { RaceSessionContext, type RaceSession } from '@race-intelligence/shared/race/session.ts';
import { chartsOf } from '@race-intelligence/shared/layout/pane.ts';
import { cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it } from 'vitest';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import { RaceRoomStore } from '../telemetry/store';
import { slowFrame, uniformWindows } from '../testing/slowFrame';
import { CAR_CHARTS, CAR_TAB } from './charts';

const ME = 'me';

/** Shows one chart after driving these samples, one a second. */
function show(
  id: string,
  driven: readonly (RaceRoomSample & { at: number })[],
  lapsToGo = 10,
  chosen?: readonly string[],
) {
  const store = new RaceRoomStore();
  store.setFollowedDrivers([ME]);
  driven.forEach(({ at, ...sample }, i) =>
    store.apply(
      slowFrame(
        ME,
        {
          simulationTime: i,
          lapNumber: Math.floor(at),
          trackPositionFraction: at - Math.floor(at),
          ...sample,
        },
        {
          capturedAtUtc: new Date(Date.UTC(2026, 0, 1) + i * 1000).toISOString(),
          operatingWindows: uniformWindows({
            tyreCold: 75,
            tyreHot: 95,
            brakeCold: 200,
            brakeHot: 700,
          }),
        },
      ),
    ),
  );
  const { Component, parts = [] } = CAR_CHARTS.find((chart) => chart.id === id)!;

  return render(
    <LiveContext value={{ store, connection: {} as LiveConnection }}>
      <RaceSessionContext value={{ selected: ME, lapsToGo } as RaceSession}>
        <Component show={chosen ?? parts.map((part) => part.id)} />
      </RaceSessionContext>
    </LiveContext>,
  ).container;
}

const wheel = (name: string) => screen.getByRole('region', { name }).textContent;

afterEach(cleanup);

describe('the charts of the car', () => {
  it('are all known by the ready-made tab', () => {
    const ids = CAR_CHARTS.map(({ id }) => id);
    expect(ids).toEqual(expect.arrayContaining(chartsOf(CAR_TAB.pane).map(({ chart }) => chart)));
  });

  it.each(CAR_CHARTS.map(({ id, name }) => [name, id]))('%s says why it is empty', (name, id) => {
    expect(show(id, []).textContent).toBe(`${name} No telemetry yet`);
    cleanup();
    expect(show(id, [{ at: 1.5 }]).textContent).toBe(`${name} Not reported by this car`);
  });

  it('shows the tread as it is seen from above, and what is outside the range', () => {
    show('tyre-temperature', [
      {
        at: 1.5,
        tyreTempFlInner: 98,
        tyreTempFlMiddle: 90,
        tyreTempFlOuter: 80,
        tyreTempFrInner: 92,
        tyreTempFrMiddle: 88,
        tyreTempFrOuter: 84,
        tyreTempRlMiddle: 60,
      },
    ]);
    expect(wheel('FL')).toBe('FL80\u200290\u200298Hot');
    expect(wheel('FR')).toBe('FR92\u200288\u200284');
    expect(wheel('RL')).toBe('RL—\u200260\u2002—Cold');
    expect(wheel('RR')).toBe('RRNot reported');
  });

  it('says how worn a tyre is at the end, or when it is gone', () => {
    const at = (lap: number) => ({
      at: lap,
      tyreWearFl: 0.02 * lap,
      tyreWearFr: 0.08 * lap,
      tyreFlatspotFr: 1,
    });
    show('tyre-wear', [at(1.5), at(2.5), at(3.5), at(4.5), at(5.5)]);
    expect(wheel('FL')).toBe('FL1132 at the end');
    expect(wheel('FR')).toBe('FR44Flat spotgone on lap 12');
  });

  it('does not call a brake cold for being cold on a straight', () => {
    const lap = [1.1, 1.5, 1.9, 2.3].map((at, i) => ({
      at,
      brakeTempFl: [400, 600, 300, 150][i]!,
      brakeTempFr: [100, 150, 120, 90][i]!,
    }));
    show('brake-temperature', lap);
    expect(wheel('FL')).toBe('FL150');
    expect(wheel('FR')).toBe('FR90Cold');
  });

  it('calls a brake hot at once, and cold only after a whole lap of it', () => {
    show('brake-temperature', [{ at: 1.5, brakeTempFl: 850, brakeTempFr: 90 }]);
    expect(wheel('FL')).toBe('FL850Hot');
    expect(wheel('FR')).toBe('FR90');
    cleanup();

    // Not reported for a while, so it can have been warm.
    show('brake-temperature', [
      { at: 1.5, brakeTempFr: 90 },
      { at: 2.1 },
      { at: 3.5, brakeTempFr: 90 },
    ]);
    expect(wheel('FR')).toBe('FR90');
  });

  it('has a row for what the engine reports, and none for the rest', () => {
    const { textContent } = show('engine', [
      { at: 1.5, engineTempCelsius: 91.6, turboPressureBar: 0.84 },
    ]);
    expect(textContent).toBe('EngineWater °C92Turbo bar0.8');
  });

  it('has only the rows that were chosen, in that order', () => {
    const driven = [{ at: 1.5, engineTempCelsius: 91.6, turboPressureBar: 0.84 }];
    expect(show('engine', driven, 10, ['turbo', 'battery', 'water']).textContent).toBe(
      'EngineTurbo bar0.8Water \u00b0C92',
    );
    cleanup();
    expect(show('engine', driven, 10, ['battery']).textContent).toBe(
      'Engine Not reported by this car',
    );
  });

  it('gives the condition as what is left', () => {
    expect(
      show('condition', [{ at: 1.5, damageEngine: 1, damageSuspension: 0.4 }]).textContent,
    ).toBe('ConditionEngine100 %Suspension40 %');
  });

  it('counts the incidents, and says how many are allowed', () => {
    const incidents = (more: RaceRoomSample) =>
      show('condition', [{ at: 1.5, incidentPoints: 4, ...more }]).textContent;

    expect(incidents({ maxIncidentPoints: 12 })).toBe('ConditionIncidents4 of 12');
    cleanup();
    expect(incidents({})).toBe('ConditionIncidents4');
  });

  it('speaks about the brakes at the front, and says what was changed', () => {
    const { textContent } = show('settings', [
      { at: 1.5, brakeBias: 0.42, absSetting: 2 },
      { at: 4.5, brakeBias: 0.42, absSetting: 0 },
    ]);
    expect(textContent).toBe('SettingsABSOff2 until lap 4Brakes, front58.0 %');
  });
});
