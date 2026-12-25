import { Term, Terms } from '@race-intelligence/shared/guide/Terms.tsx';
import type { Chart } from '@race-intelligence/shared/layout/catalogue.ts';
import type { ReadyTab } from '@race-intelligence/shared/layout/TabStore.ts';
import { needsCollector } from '@race-intelligence/shared/race/needsCollector.ts';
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
  BRAKE_TEMPERATURE,
  HARDEST_BRAKING,
  TYRE_DIRT,
  TYRE_GRIP,
  TYRE_PRESSURE,
  TYRE_TEMPERATURE,
  TYRE_WEAR,
} from './wheelCharts';
import { WheelTrends } from './WheelTrends';

const CAR = { subject: 'Car', missing: needsCollector };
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
    Terms: () => (
      <Terms>
        <Term name="FL, FR, RL, RR">
          Front left, front right, rear left and rear right. The four are always where they are on
          the car, and to the same scale.
        </Term>
        <Term name="Three numbers">
          Across the tread as seen from above, so the two inner sides face each other.
        </Term>
        <Term name="Line and area">
          The line is the middle of the tread, and the area goes from the inner side to the outer.
        </Term>
        <Term name="Lighter band">The range that RaceRoom gives for the tyre.</Term>
        <Term name={<mark>Hot</mark>} label="Hot, Cold">
          Some part of the tread is outside that range.
        </Term>
        <Term name="White line">New tyres or more fuel.</Term>
      </Terms>
    ),
    Component: () => <WheelTrends chart={TYRE_TEMPERATURE} />,
  },
  {
    ...WHEELS,
    id: 'tyre-pressure',
    name: 'Tyre pressure',
    about: 'The pressure in each tyre over the laps.',
    Component: () => <WheelTrends chart={TYRE_PRESSURE} />,
  },
  {
    ...WHEELS,
    id: 'tyre-wear',
    name: 'Tyre wear',
    about: 'How much of each tyre is gone, and how much will be at the end of the race.',
    Terms: () => (
      <Terms>
        <Term name="Dashed line">
          Where the wear goes if it continues like the last five laps. It needs one lap on the
          tyres, and a race with a known end.
        </Term>
        <Term name={<mark>Flat spot</mark>} label="Flat spot">
          The tyre has been locked long enough to wear flat in one place.
        </Term>
      </Terms>
    ),
    Component: () => <WheelTrends chart={TYRE_WEAR} />,
  },
  {
    ...WHEELS,
    id: 'tyre-grip',
    name: 'Tyre grip',
    about: 'How much of its grip each tyre has had left, on the average of every lap.',
    Terms: () => (
      <Terms>
        <Term name="Lower than before">
          The tyre slides more or for longer. In a single corner it goes up and down too much to
          read.
        </Term>
      </Terms>
    ),
    Component: () => <WheelTrends chart={TYRE_GRIP} />,
  },
  {
    ...WHEELS,
    id: 'tyre-dirt',
    name: 'Dirt on the tyres',
    about: 'How much dirt each tyre has picked up.',
    Component: () => <WheelTrends chart={TYRE_DIRT} />,
  },
  {
    ...WHEELS,
    id: 'brake-temperature',
    name: 'Brake temperature',
    about: 'Each brake now, and the warmest it was on every lap.',
    Terms: () => (
      <Terms>
        <Term name="Number and line">
          The number is the temperature now. The line has one step for each lap: the warmest the
          brake was.
        </Term>
        <Term name={<mark>Cold</mark>} label="Hot, Cold">
          Hot is above RaceRoom&apos;s range now or during the last lap. Cold means that the brake
          did not get up to the range on the whole of the last lap.
        </Term>
      </Terms>
    ),
    Component: () => <WheelTrends chart={BRAKE_TEMPERATURE} />,
  },
  {
    ...WHEELS,
    id: 'hardest-braking',
    name: 'Hardest braking',
    about: 'The most each brake was pressed with on every lap.',
    Component: () => <WheelTrends chart={HARDEST_BRAKING} />,
  },
  {
    ...CAR,
    id: 'fuel',
    name: 'Fuel',
    least: { width: 200, height: 130 },
    about: 'The fuel in the tank, and how much is left at the end of the race.',
    Terms: () => (
      <Terms>
        <Term name="Dashed line">
          What is left if the car uses as much as on the last five laps, the same as Spare fuel.
        </Term>
      </Terms>
    ),
    Component: Fuel,
  },
  {
    ...CAR,
    id: 'engine',
    name: 'Engine',
    least: { width: 220, height: 170 },
    about: 'Temperatures, pressures and energy over the laps. Only what the car reports.',
    Terms: () => (
      <Terms>
        <Term name="Oil pressure, Turbo">
          The number is now. The line is the average of each lap for the oil pressure and the
          highest for the turbo.
        </Term>
      </Terms>
    ),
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
