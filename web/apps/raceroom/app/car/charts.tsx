import type { Chart } from '@race-intelligence/shared/layout/catalogue.ts';
import type { ReadyTab } from '@race-intelligence/shared/layout/TabStore.ts';
import { ofTelemetry } from '@race-intelligence/shared/race/needsCollector.ts';
import { useRaceSession, type RaceSession } from '@race-intelligence/shared/race/session.ts';
import { useCar } from '../telemetry/hooks';
import {
  absentIn,
  Condition,
  CONDITION,
  Engine,
  ENGINE,
  Fuel,
  leastEngine,
  leastStates,
  Settings,
  SETTINGS,
} from './CarTrends';
import { LiveCar } from './carView';
import {
  LIVE_BRAKE_TEMPERATURE_TERMS,
  LIVE_FUEL_TERMS,
  LIVE_TYRE_WEAR_TERMS,
  TYRE_GRIP_TERMS,
  TYRE_TEMPERATURE_TERMS,
  WHEEL_TERMS,
} from './chartTerms';
import {
  BRAKE_TEMPERATURE,
  HARDEST_BRAKING,
  TYRE_DIRT,
  TYRE_GRIP,
  TYRE_PRESSURE,
  TYRE_TEMPERATURE,
  TYRE_WEAR,
} from './wheelCharts';
import { WheelTrends } from './WheelTrends';

const CAR = { subject: 'Car', ...ofTelemetry };
const WHEELS = { ...CAR, subject: 'Tyres and brakes', least: { width: 230, height: 190 } };

/** What the followed car has never reported. */
const absentLive = (rows: Parameters<typeof absentIn>[1]) =>
  function useAbsent() {
    return absentIn(useCar(useRaceSession().selected), rows);
  };

/** Without where the car comes from. */
const CHARTS: readonly Chart<RaceSession>[] = [
  {
    ...WHEELS,
    id: 'tyre-temperature',
    name: 'Tyre temperature',
    about: 'The tread of each tyre over the laps, with the range it works best in.',
    terms: TYRE_TEMPERATURE_TERMS,
    see: ['live-tyre-pressure', 'live-tyre-grip'],
    Component: () => <WheelTrends chart={TYRE_TEMPERATURE} />,
  },
  {
    ...WHEELS,
    id: 'tyre-pressure',
    name: 'Tyre pressure',
    about: 'The pressure in each tyre over the laps.',
    terms: WHEEL_TERMS,
    see: ['live-tyre-temperature'],
    Component: () => <WheelTrends chart={TYRE_PRESSURE} />,
  },
  {
    ...WHEELS,
    id: 'tyre-wear',
    name: 'Tyre wear',
    about: 'How much of each tyre is gone, and how much will be at the end of the race.',
    terms: LIVE_TYRE_WEAR_TERMS,
    see: ['live-tyre-grip', 'live-laps-driven'],
    Component: () => <WheelTrends chart={TYRE_WEAR} />,
  },
  {
    ...WHEELS,
    id: 'tyre-grip',
    name: 'Tyre grip',
    about: 'How much of its grip each tyre has had left, on the average of every lap.',
    terms: TYRE_GRIP_TERMS,
    see: ['live-tyre-wear', 'live-tyre-temperature'],
    Component: () => <WheelTrends chart={TYRE_GRIP} />,
  },
  {
    ...WHEELS,
    id: 'tyre-dirt',
    name: 'Dirt on the tyres',
    about: 'How much dirt each tyre has picked up.',
    terms: WHEEL_TERMS,
    see: ['live-tyre-grip'],
    Component: () => <WheelTrends chart={TYRE_DIRT} />,
  },
  {
    ...WHEELS,
    id: 'brake-temperature',
    name: 'Brake temperature',
    about: 'Each brake now, and the warmest it was on every lap.',
    terms: LIVE_BRAKE_TEMPERATURE_TERMS,
    see: ['live-hardest-braking'],
    Component: () => <WheelTrends chart={BRAKE_TEMPERATURE} />,
  },
  {
    ...WHEELS,
    id: 'hardest-braking',
    name: 'Hardest braking',
    about: 'The most each brake was pressed with on every lap.',
    terms: WHEEL_TERMS,
    see: ['live-brake-temperature'],
    Component: () => <WheelTrends chart={HARDEST_BRAKING} />,
  },
  {
    ...CAR,
    id: 'fuel',
    name: 'Fuel',
    least: { width: 200, height: 130 },
    about: 'The fuel in the tank, and how much is left at the end of the race.',
    terms: LIVE_FUEL_TERMS,
    see: ['live-figures', 'live-laps-driven'],
    Component: Fuel,
  },
  {
    ...CAR,
    id: 'engine',
    name: 'Engine',
    least: { width: 220, height: 170 },
    about: 'Temperatures, pressures and energy over the laps. Only what the car reports.',
    see: ['live-condition', 'live-settings'],
    parts: ENGINE,
    leastWith: leastEngine,
    useAbsent: absentLive(ENGINE),
    Component: Engine,
  },
  {
    ...CAR,
    id: 'condition',
    name: 'Condition',
    least: { width: 190, height: 110 },
    about:
      'How much is left of the engine, the gearbox, the aerodynamics and the suspension, and the incident points.',
    see: ['live-board-warnings', 'live-engine'],
    parts: CONDITION,
    leastWith: leastStates,
    useAbsent: absentLive(CONDITION),
    Component: Condition,
  },
  {
    ...CAR,
    id: 'settings',
    name: 'Settings',
    least: { width: 190, height: 145 },
    about: 'Driver aids, brake balance and engine settings, with what was changed last and when.',
    see: ['live-engine'],
    parts: SETTINGS,
    leastWith: leastStates,
    useAbsent: absentLive(SETTINGS),
    Component: Settings,
  },
];

/** RaceRoom's charts of the car that is followed. */
export const CAR_CHARTS: readonly Chart<RaceSession>[] = CHARTS.map((chart) => ({
  ...chart,
  Component: (props) => (
    <LiveCar>
      <chart.Component {...props} />
    </LiveCar>
  ),
}));

const column = (size: number, ...parts: readonly (readonly [chart: string, size: number])[]) => ({
  size,
  pane: {
    split: 'column' as const,
    parts: parts.map(([chart, share]) => ({ size: share, pane: { chart } })),
  },
});

/** The ready-made tab about the car. */
export const CAR_TAB: ReadyTab = {
  id: 'car',
  name: 'Car',
  pane: {
    split: 'row',
    parts: [
      column(0.26, ['tyre-temperature', 0.5], ['tyre-pressure', 0.5]),
      column(0.25, ['tyre-wear', 0.5], ['tyre-grip', 0.5]),
      column(0.25, ['brake-temperature', 0.41], ['hardest-braking', 0.36], ['condition', 0.23]),
      column(0.24, ['fuel', 0.27], ['engine', 0.42], ['settings', 0.31]),
    ],
  },
};
