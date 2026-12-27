import { useMemo } from 'react';
import type { StoredSessionData } from '@race-intelligence/shared/compare/storedSession.ts';
import {
  formatLapTime,
  formatNumber,
  NOT_REPORTED,
} from '@race-intelligence/shared/format/format.ts';
import type { StoredLap } from '@race-intelligence/shared/history/contracts.ts';
import type { Chart } from '@race-intelligence/shared/layout/catalogue.ts';
import { leastTable } from '@race-intelligence/shared/layout/parts.ts';
import { ordinaryLaps } from '@race-intelligence/shared/race/ordinaryLaps.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import type { SimStored } from '@race-intelligence/shared/stored/simStored.ts';
import { WHEELS } from '../telemetry/contracts';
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
import type { CarSamples } from './CarHistory';
import { useCarView } from './carView';
import {
  BRAKE_TEMPERATURE_TERMS,
  chosenLap,
  LAP_TIME_TERMS,
  PEDALS_AND_GEARS_TERMS,
  STINT_PACE_TERMS,
  STINT_TERMS,
  TYRE_GRIP_TERMS,
  TYRE_TEMPERATURE_TERMS,
  TYRE_WEAR_TERMS,
  WHEEL_TERMS,
} from './chartTerms';
import { CAR_TAB } from './charts';
import { PEDALS_AND_GEARS, PedalsAndGears } from './PedalsAndGears';
import { StintPace } from './StintPace';
import { StoredCar, useStoredLaps } from './StoredCar';
import { fuelByLap, stintsOf } from './storedSamples';
import { rangeOf, viewOf, type Scale } from './trends';
import {
  BRAKE_TEMPERATURE,
  HARDEST_BRAKING,
  TYRE_DIRT,
  TYRE_GRIP,
  TYRE_PRESSURE,
  TYRE_TEMPERATURE,
  TYRE_WEAR,
} from './wheelCharts';
import { Missing, WheelTrends } from './WheelTrends';

/** Something with one number for each lap. */
interface OfLap {
  readonly name: string;
  readonly unit: string;
  /** By lap. One without a number is absent. */
  readonly read: (laps: readonly StoredLap[], samples: CarSamples) => ReadonlyMap<number, number>;
  readonly format: (value: number) => string;
  /** Whether it counts for less on a lap that is not valid. */
  readonly judged?: boolean;
  /** Which laps belong in the line. All of them when this is absent. */
  readonly ordinary?: (laps: readonly StoredLap[]) => ReadonlySet<number>;
  readonly scale: Scale;
}

const LAP_TIME: OfLap = {
  name: 'Lap time',
  unit: '',
  read: (laps) =>
    new Map(
      laps.flatMap(({ lapNumber, lapTimeMs }) =>
        lapTimeMs === undefined ? [] : [[lapNumber, lapTimeMs] as const],
      ),
    ),
  format: formatLapTime,
  judged: true,
  ordinary: (laps) =>
    new Set(
      ordinaryLaps(
        laps.flatMap(({ lapNumber, lapTimeMs: value, isValid: valid }) =>
          value === undefined ? [] : [{ lapNumber, value, valid }],
        ),
      ).map(({ lapNumber }) => lapNumber),
    ),
  scale: { least: 1000, label: (value) => formatLapTime(value).slice(0, -2) },
};

const FUEL_USED: OfLap = {
  name: 'Fuel used',
  unit: 'L',
  // From the tank. What RaceRoom reports for a lap is its own estimate of the use.
  read: (_, samples) => fuelByLap(samples),
  format: (value) => formatNumber(value, 2),
  scale: { least: 0.5, within: [0, Infinity] },
};

/** One step for each lap, on the same laps as the other charts of the car. */
function LapSteps({ chart }: { chart: OfLap }) {
  const { samples, lap: chosen, onLap } = useCarView();
  const laps = useStoredLaps();
  const values = useMemo(() => chart.read(laps, samples), [chart, laps, samples]);
  const drawing = useMemo(() => {
    const ordinary = chart.ordinary?.(laps);
    const steps = Array.from({ length: Math.max(0, ...values.keys()) }, (_, i) => {
      const value = values.get(i + 1);
      const shown = value !== undefined && ordinary?.has(i + 1) !== false ? value : Number.NaN;
      return [[i + 1, shown] as const, [i + 2, shown] as const];
    }).flat();
    if (samples.count === 0 || values.size === 0) {
      return null;
    }

    const line = { laps: steps.map(([lap]) => lap), values: steps.map(([, value]) => value) };
    return {
      line,
      view: viewOf(samples),
      range: rangeOf([line], chart.scale),
      stops: samples.services.map((at) => samples.laps[at]!),
      named: true,
      ...(chosen !== undefined && { chosen }),
      ...(chart.scale.label && { label: chart.scale.label }),
    };
  }, [chart, values, laps, samples, chosen]);
  if (drawing === null) {
    return <Missing name={chart.name} />;
  }

  const value = chosen === undefined ? undefined : values.get(chosen);
  const isInvalid = laps.some(({ lapNumber, isValid }) => lapNumber === chosen && !isValid);

  return (
    <div className="car-chart fits">
      <h2>
        {chart.name} {chart.unit !== '' && <small>{chart.unit}</small>}
      </h2>
      <p className="car-chart__now">
        <b>{value === undefined ? NOT_REPORTED : chart.format(value)}</b>
        {chart.judged === true && isInvalid && <small>Not valid</small>}
      </p>
      <TrendCanvas drawing={drawing} onLap={onLap} />
    </div>
  );
}

/** What every set of tyres did. */
function CarStints() {
  const { samples } = useCarView();
  const laps = useStoredLaps();
  const stints = useMemo(
    () => (samples.count === 0 ? [] : stintsOf(samples, laps)),
    [samples, laps],
  );
  if (stints.length === 0) {
    return <Missing name="Tyre stints" />;
  }

  return (
    <table className="car-stints fits">
      <caption className="visually-hidden">Tyre stints</caption>
      <colgroup span={3} />
      <colgroup span={4} />
      <colgroup span={4} />
      <thead>
        <tr>
          <th scope="col" rowSpan={2}>
            Laps
          </th>
          <th scope="col" rowSpan={2}>
            Lap time
          </th>
          <th scope="col" rowSpan={2}>
            Fuel, L
          </th>
          <th scope="colgroup" colSpan={4}>
            Wear, %
          </th>
          <th scope="colgroup" colSpan={4}>
            Tyre, °C
          </th>
        </tr>
        <tr>
          {['wear', 'temperature'].flatMap((group) =>
            WHEELS.map((wheel) => (
              <th key={group + wheel} scope="col">
                {wheel}
              </th>
            )),
          )}
        </tr>
      </thead>
      <tbody>
        {stints.map(({ from, to, paceMs, fuelPerLap, wearPerLap, temperature }) => (
          <tr key={from}>
            <th scope="row">{from === to ? from : `${from} to ${to}`}</th>
            <td>{formatLapTime(paceMs)}</td>
            <td>{formatNumber(fuelPerLap, 2)}</td>
            {wearPerLap.map((wear, i) => (
              <td key={WHEELS[i]}>{formatNumber(wear && wear * 100, 1)}</td>
            ))}
            {temperature.map((celsius, i) => (
              <td key={WHEELS[i]}>{formatNumber(celsius, 0)}</td>
            ))}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** What the car did not report in this session. */
const absentStored = (rows: Parameters<typeof absentIn>[1]) =>
  function useAbsent() {
    const { samples } = useCarView();
    // Nothing is known to be absent before it is loaded.
    const absent = samples.count === 0 ? [] : [...absentIn(samples, rows).keys()];
    return new Map(absent.map((id) => [id, 'Not recorded']));
  };

const CAR = { subject: 'Car', needs: 'Telemetry of the driver in that session.' };
const OF_WHEELS = {
  ...CAR,
  subject: 'Tyres and brakes',
  least: { width: 230, height: 190 },
};

/** RaceRoom's charts of the car in a stored session. */
const CHARTS: readonly Chart<StoredSessionData>[] = [
  {
    ...CAR,
    id: 'car-lap-time',
    name: 'Lap time',
    least: { width: 200, height: 120 },
    about: 'The laps of the car, over the same axis as everything else about it.',
    terms: LAP_TIME_TERMS,
    see: ['stored-lap-sectors', 'stored-car-stints'],
    Component: () => <LapSteps chart={LAP_TIME} />,
  },
  {
    ...CAR,
    id: 'car-stints',
    name: 'Tyre stints',
    least: { width: 430, height: 110 },
    about: 'How each set of tyres did.',
    terms: STINT_TERMS,
    see: ['stored-stint-pace', 'stored-stints', 'stored-tyre-wear'],
    Component: CarStints,
  },
  {
    ...CAR,
    id: 'stint-pace',
    name: 'Stint pace',
    least: { width: 300, height: 200 },
    about: 'How fast the car was over each stint, without what the fuel does to it.',
    terms: STINT_PACE_TERMS,
    see: ['stored-car-stints', 'stored-car-lap-time', 'stored-tyre-wear'],
    Component: StintPace,
  },
  {
    ...CAR,
    id: 'pedals-gears',
    name: 'Pedals and gears',
    least: { width: 380, height: 120 },
    about: 'How much of every lap the driver used the pedals, and the car was in each gear.',
    terms: PEDALS_AND_GEARS_TERMS,
    see: ['stored-fuel-used', 'histograms'],
    parts: PEDALS_AND_GEARS,
    leastWith: leastTable(PEDALS_AND_GEARS, 120),
    Component: PedalsAndGears,
  },
  {
    ...OF_WHEELS,
    id: 'tyre-temperature',
    name: 'Tyre temperature',
    about: 'The tread of each tyre over the laps, with the range it works best in.',
    terms: [...TYRE_TEMPERATURE_TERMS, chosenLap()],
    see: ['stored-tyre-pressure', 'stored-tyre-grip'],
    Component: () => <WheelTrends chart={TYRE_TEMPERATURE} />,
  },
  {
    ...OF_WHEELS,
    id: 'tyre-pressure',
    name: 'Tyre pressure',
    about: 'The pressure in each tyre over the laps.',
    terms: [...WHEEL_TERMS, chosenLap()],
    see: ['stored-tyre-temperature'],
    Component: () => <WheelTrends chart={TYRE_PRESSURE} />,
  },
  {
    ...OF_WHEELS,
    id: 'tyre-wear',
    name: 'Tyre wear',
    about: 'How much of each tyre was gone.',
    terms: [...TYRE_WEAR_TERMS, chosenLap()],
    see: ['stored-tyre-grip', 'stored-car-stints'],
    Component: () => <WheelTrends chart={TYRE_WEAR} />,
  },
  {
    ...OF_WHEELS,
    id: 'tyre-grip',
    name: 'Tyre grip',
    about: 'How much of its grip each tyre had left, on the average of every lap.',
    terms: [...TYRE_GRIP_TERMS, chosenLap('The numbers are the averages of it.')],
    see: ['stored-tyre-wear', 'stored-tyre-temperature'],
    Component: () => <WheelTrends chart={TYRE_GRIP} />,
  },
  {
    ...OF_WHEELS,
    id: 'tyre-dirt',
    name: 'Dirt on the tyres',
    about: 'How much dirt each tyre had picked up.',
    terms: [...WHEEL_TERMS, chosenLap()],
    see: ['stored-tyre-grip'],
    Component: () => <WheelTrends chart={TYRE_DIRT} />,
  },
  {
    ...OF_WHEELS,
    id: 'brake-temperature',
    name: 'Brake temperature',
    about: 'The warmest each brake was on every lap.',
    terms: [...BRAKE_TEMPERATURE_TERMS, chosenLap('The numbers are the warmest of it.')],
    see: ['stored-hardest-braking'],
    Component: () => <WheelTrends chart={BRAKE_TEMPERATURE} />,
  },
  {
    ...OF_WHEELS,
    id: 'hardest-braking',
    name: 'Hardest braking',
    about: 'The most each brake was pressed with on every lap.',
    terms: [...WHEEL_TERMS, chosenLap('The numbers are the hardest of it.')],
    see: ['stored-brake-temperature'],
    Component: () => <WheelTrends chart={HARDEST_BRAKING} />,
  },
  {
    ...CAR,
    id: 'fuel',
    name: 'Fuel',
    least: { width: 200, height: 130 },
    about: 'The fuel in the tank.',
    terms: [chosenLap()],
    see: ['stored-fuel-used'],
    Component: Fuel,
  },
  {
    ...CAR,
    id: 'fuel-used',
    name: 'Fuel used',
    least: { width: 200, height: 120 },
    about: 'What every lap took. A lap on which the car was filled up is left out.',
    terms: [chosenLap('The number is what it took.')],
    see: ['stored-fuel', 'stored-car-stints'],
    Component: () => <LapSteps chart={FUEL_USED} />,
  },
  {
    ...CAR,
    id: 'engine',
    name: 'Engine',
    least: { width: 220, height: 170 },
    about: 'Temperatures, pressures and energy over the laps. Only what was recorded.',
    terms: [chosenLap()],
    see: ['stored-condition', 'stored-settings'],
    parts: ENGINE,
    leastWith: leastEngine,
    useAbsent: absentStored(ENGINE),
    Component: Engine,
  },
  {
    ...CAR,
    id: 'condition',
    name: 'Condition',
    least: { width: 190, height: 110 },
    about:
      'How much was left of the engine, the gearbox, the aerodynamics and the suspension, and the incident points.',
    see: ['stored-engine'],
    parts: CONDITION,
    leastWith: leastStates,
    useAbsent: absentStored(CONDITION),
    Component: Condition,
  },
  {
    ...CAR,
    id: 'settings',
    name: 'Settings',
    least: { width: 190, height: 145 },
    about: 'Driver aids, brake balance and engine settings, with what was changed last and when.',
    see: ['stored-engine'],
    parts: SETTINGS,
    leastWith: leastStates,
    useAbsent: absentStored(SETTINGS),
    Component: Settings,
  },
];

const column = (size: number, ...parts: readonly (readonly [chart: string, size: number])[]) => ({
  size,
  pane: {
    split: 'column' as const,
    parts: parts.map(([chart, share]) => ({ size: share, pane: { chart } })),
  },
});

/** What RaceRoom adds to a stored session. */
export const STORED_CAR: SimStored = {
  charts: CHARTS,
  tabs: [
    {
      id: CAR_TAB.id,
      name: CAR_TAB.name,
      pane: {
        split: 'row',
        parts: [
          column(
            0.25,
            ['car-lap-time', 0.16],
            ['tyre-temperature', 0.28],
            ['tyre-pressure', 0.28],
            ['pedals-gears', 0.28],
          ),
          column(
            0.27,
            ['car-stints', 0.14],
            ['stint-pace', 0.28],
            ['tyre-wear', 0.29],
            ['tyre-grip', 0.29],
          ),
          column(0.25, ['fuel-used', 0.2], ['brake-temperature', 0.4], ['hardest-braking', 0.4]),
          column(0.23, ['fuel', 0.2], ['engine', 0.35], ['settings', 0.25], ['condition', 0.2]),
        ],
      },
    },
  ],
  Frame: StoredCar,
};
