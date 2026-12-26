import { useMemo } from 'react';
import { formatNumber, NOT_REPORTED } from '@race-intelligence/shared/format/format.ts';
import type { ChartProps, Size } from '@race-intelligence/shared/layout/catalogue.ts';
import { pick, type ChartPart } from '@race-intelligence/shared/layout/parts.ts';
import type { TrendDrawing } from '@race-intelligence/shared/race/drawTrend.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import { isKnown, lastChange, ofLaps, type CarChannel, type CarSamples } from './CarHistory';
import { DAMAGE_PARTS, toCondition } from './damage';
import { useCarView } from './carView';
import { expect, rangeOf, viewOf, type Scale } from './trends';
import { Missing } from './WheelTrends';

/** The channel over the laps so far, with the stops. */
function trendOf(
  samples: CarSamples,
  name: CarChannel,
  scale: Scale,
  perLap?: 'highest' | 'average',
  isOver = false,
): TrendDrawing {
  const line =
    perLap === undefined
      ? { laps: samples.laps, values: samples.channels[name], count: samples.count }
      : ofLaps(samples, samples.channels[name], perLap, isOver);

  return {
    line,
    view: viewOf(samples),
    range: rangeOf([line], scale),
    stops: samples.services.map((at) => samples.laps[at]!),
    ...(scale.label && { label: scale.label }),
  };
}

const latest = (samples: CarSamples, name: CarChannel) =>
  samples.channels[name][samples.count - 1]!;

/** What is in the tank, and what is left of it at the end. */
export function Fuel() {
  const { samples, now, burnPerLap, finish, lap, onLap } = useCarView();

  const fuel = useMemo(() => {
    if (!isKnown(samples, 'fuelLeft')) {
      return null;
    }

    const expected = expect(
      samples,
      latest(samples, 'fuelLeft'),
      burnPerLap && -burnPerLap,
      finish,
      0,
    );
    const drawing = trendOf(samples, 'fuelLeft', { least: 5, with: [0], within: [0, Infinity] });

    return {
      expected,
      drawing: {
        ...drawing,
        view: viewOf(samples, finish),
        expected,
        named: true,
        ...(lap !== undefined && { chosen: lap }),
      },
    };
  }, [samples, burnPerLap, finish, lap]);

  if (fuel === null) {
    return <Missing name="Fuel" />;
  }

  const { expected, drawing } = fuel;
  const left = latest(now, 'fuelLeft');
  return (
    <div className="car-chart fits">
      <h2>
        Fuel <small>L</small>
      </h2>
      <p className="car-chart__now">
        <b>{Number.isNaN(left) ? NOT_REPORTED : left.toFixed(1)}</b>
        {expected !== null && (
          <small>
            {expected.reached
              ? `empty on lap ${Math.floor(expected.lap)}`
              : `${expected.value.toFixed(1)} at the end`}
          </small>
        )}
      </p>
      <TrendCanvas drawing={drawing} onLap={onLap} />
    </div>
  );
}

interface Row extends ChartPart {
  readonly channel: CarChannel;
  readonly unit: string;
  readonly scale: Scale;
  readonly digits?: number;
  /** For what goes up and down with the throttle. */
  readonly perLap?: 'highest' | 'average';
}

export const ENGINE: readonly Row[] = [
  {
    id: 'water',
    name: 'Water',
    about: 'The temperature of the cooling water.',
    channel: 'engineTempCelsius',
    unit: '\u00b0C',
    scale: { least: 20 },
  },
  {
    id: 'oil',
    name: 'Oil',
    about: 'The temperature of the oil.',
    channel: 'engineOilTempCelsius',
    unit: '\u00b0C',
    scale: { least: 20 },
  },
  {
    id: 'oil-pressure',
    name: 'Oil pressure',
    about: 'The number is now, and the line is the average of each lap.',
    channel: 'engineOilPressureKpa',
    unit: 'kPa',
    scale: { least: 100 },
    perLap: 'average',
  },
  {
    id: 'fuel-pressure',
    name: 'Fuel pressure',
    about: 'It falls when the tank is almost empty.',
    channel: 'fuelPressureKpa',
    unit: 'kPa',
    scale: { least: 20 },
  },
  {
    id: 'turbo',
    name: 'Turbo',
    about: 'The number is now, and the line is the highest of each lap.',
    channel: 'turboPressureBar',
    unit: 'bar',
    scale: { least: 0.5 },
    digits: 1,
    perLap: 'highest',
  },
  {
    id: 'battery',
    name: 'Battery',
    about: 'How much is in it.',
    channel: 'batteryStateOfChargePercent',
    unit: '%',
    scale: { least: 20 },
  },
  {
    id: 'virtual-energy',
    name: 'Virtual energy',
    about: 'What is left of what the rules allow for the stint.',
    channel: 'virtualEnergyLeftMj',
    unit: 'MJ',
    scale: { least: 50 },
  },
];

/** Those of the rows that this car has never reported. */
export function absentIn(
  samples: CarSamples,
  rows: readonly { readonly id: string; readonly channel: CarChannel }[],
): ReadonlyMap<string, string> {
  return new Map(
    rows
      .filter(({ channel }) => !isKnown(samples, channel))
      .map(({ id }) => [id, samples.count === 0 ? 'No telemetry yet' : 'Not reported by this car']),
  );
}

/** The measurements of the engine that the car has ever reported. */
export function Engine({ show }: ChartProps) {
  const { samples, now, lap, onLap } = useCarView();
  const shown = useMemo(
    () =>
      pick(ENGINE, show)
        .filter(({ channel }) => isKnown(samples, channel))
        .map((row) => ({
          ...row,
          drawing: {
            ...trendOf(samples, row.channel, row.scale, row.perLap, lap !== undefined),
            ...(lap !== undefined && { chosen: lap }),
          },
        })),
    [samples, lap, show],
  );
  if (shown.length === 0) {
    return <Missing name="Engine" />;
  }

  return (
    <div className="car-chart fits">
      <h2>Engine</h2>
      <dl className="car-rows">
        {shown.map(({ channel, name, unit, digits = 0, drawing }) => {
          const value = latest(now, channel);
          return (
            <div key={channel}>
              <dt>
                {name} <small>{unit}</small>
              </dt>
              <dd>
                <b>{formatNumber(value, digits)}</b>
              </dd>
              <dd>
                <TrendCanvas drawing={drawing} onLap={onLap} />
              </dd>
            </div>
          );
        })}
      </dl>
    </div>
  );
}

const offOr = (value: number) => (value === 0 ? 'Off' : value.toFixed(0));
const count = (value: number) => value.toFixed(0);

interface State extends ChartPart {
  readonly channel: CarChannel;
  readonly format: (value: number) => string;
  /** The most there can be of it. */
  readonly of?: CarChannel;
}

/** What the driver can change on the way. */
export const SETTINGS: readonly State[] = [
  {
    id: 'abs',
    name: 'ABS',
    about: 'The step it is on.',
    channel: 'absSetting',
    format: offOr,
  },
  {
    id: 'traction-control',
    name: 'Traction control',
    about: 'The step it is on.',
    channel: 'tractionControlSetting',
    format: offOr,
  },
  // The simulator says how much of it is at the rear. Everybody speaks about the front.
  {
    id: 'brake-balance',
    name: 'Brakes, front',
    about: 'How much of the braking the front wheels do.',
    channel: 'brakeBias',
    format: (rear) => `${((1 - rear) * 100).toFixed(1)} %`,
  },
  {
    id: 'engine-map',
    name: 'Engine map',
    about: 'The setting of the engine.',
    channel: 'engineMapSetting',
    format: count,
  },
  {
    id: 'engine-braking',
    name: 'Engine braking',
    about: 'How much the engine brakes when the throttle is let go.',
    channel: 'engineBrakeSetting',
    format: count,
  },
  {
    id: 'push-to-pass',
    name: 'Push to pass left',
    about: 'How many times it can still be used.',
    channel: 'pushToPassAmountLeft',
    format: count,
  },
  {
    id: 'drs',
    name: 'DRS left',
    about: 'How many times it can still be used.',
    channel: 'drsActivationsLeft',
    format: count,
  },
];

export const CONDITION: readonly State[] = [
  ...DAMAGE_PARTS.map(({ key, id, label }) => ({
    id,
    name: label,
    about: 'How much is left of it.',
    channel: key,
    format: (left: number) => `${Math.round((toCondition(left) ?? 0) * 100)} %`,
  })),
  {
    id: 'incidents',
    name: 'Incidents',
    about: 'The points so far, and the most there can be.',
    channel: 'incidentPoints',
    format: count,
    of: 'maxIncidentPoints',
  },
];

/** What seldom changes: how it is, and how it was before the last change. */
function States({ name, states }: { name: string; states: readonly State[] }) {
  const { samples, now } = useCarView();
  const shown = states.filter(({ channel }) => isKnown(samples, channel));
  if (shown.length === 0) {
    return <Missing name={name} />;
  }

  return (
    <div className="car-chart fits">
      <h2>{name}</h2>
      <dl className="car-states">
        {shown.map(({ channel, name, format, of }) => {
          const most = of === undefined ? Number.NaN : latest(now, of);
          const value = latest(now, channel);
          const change = lastChange(now, channel);
          return (
            <div key={channel}>
              <dt>{name}</dt>
              <dd>
                <b>
                  {Number.isNaN(value) ? NOT_REPORTED : format(value)}
                  {most > 0 && ` of ${format(most)}`}
                </b>
                {change !== null && (
                  <small>{`${format(change.from)} until lap ${change.lap}`}</small>
                )}
              </dd>
            </div>
          );
        })}
      </dl>
    </div>
  );
}

export const Settings = ({ show }: ChartProps) => (
  <States name="Settings" states={pick(SETTINGS, show)} />
);
export const Condition = ({ show }: ChartProps) => (
  <States name="Condition" states={pick(CONDITION, show)} />
);

/** The least room for these: a heading, and a line for each. */
export const leastEngine = (show: readonly string[]): Size => ({
  width: 220,
  height: 44 + 18 * show.length,
});
export const leastStates = (show: readonly string[]): Size => ({
  width: 190,
  height: 42 + 15 * show.length,
});
