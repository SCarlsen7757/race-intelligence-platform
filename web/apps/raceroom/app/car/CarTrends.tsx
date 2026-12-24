import { useMemo } from 'react';
import { formatNumber, NOT_REPORTED } from '@race-intelligence/shared/format/format.ts';
import type { TrendDrawing } from '@race-intelligence/shared/race/drawTrend.ts';
import { useRaceSession } from '@race-intelligence/shared/race/session.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import { useCar, useLapSummaries } from '../telemetry/hooks';
import { isKnown, lastChange, ofLaps, type CarChannel, type CarSamples } from './CarHistory';
import { DAMAGE_PARTS, toCondition } from './damage';
import { modelFrom } from './fuel';
import { expect, finishLap, rangeOf, type Scale } from './trends';
import { Missing } from './WheelTrends';

/** The channel over the laps so far, with the stops. */
function trendOf(
  samples: CarSamples,
  name: CarChannel,
  scale: Scale,
  perLap?: 'highest' | 'average',
): TrendDrawing {
  const line =
    perLap === undefined
      ? { laps: samples.laps, values: samples.channels[name], count: samples.count }
      : ofLaps(samples, samples.channels[name], perLap);
  const from = samples.laps[0]!;

  return {
    line,
    view: [from, Math.max(from + 1, samples.laps[samples.count - 1]!)],
    range: rangeOf([line], scale),
    stops: samples.services.map((at) => samples.laps[at]!),
    ...(scale.label && { label: scale.label }),
  };
}

const latest = (samples: CarSamples, name: CarChannel) =>
  samples.channels[name][samples.count - 1]!;

/** What is in the tank, and what is left of it at the end. */
export function Fuel() {
  const { selected, lapsToGo } = useRaceSession();
  const samples = useCar(selected);
  // The same use as in the key figures, so that the two never disagree.
  const { burnPerLap } = modelFrom(useLapSummaries(selected));
  const finish = finishLap(samples, lapsToGo);

  const fuel = useMemo(() => {
    if (!isKnown(samples, 'fuelLeft')) {
      return null;
    }

    const left = latest(samples, 'fuelLeft');
    const expected = expect(samples, left, burnPerLap && -burnPerLap, finish, 0);
    const drawing = trendOf(samples, 'fuelLeft', { least: 5, with: [0], within: [0, Infinity] });

    return {
      left,
      expected,
      drawing: {
        ...drawing,
        view: [drawing.view[0], Math.max(drawing.view[1], finish ?? 0)] as const,
        expected,
        named: true,
      },
    };
  }, [samples, burnPerLap, finish]);

  if (fuel === null) {
    return <Missing name="Fuel" samples={samples} />;
  }

  const { left, expected, drawing } = fuel;
  return (
    <div className="car-chart">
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
      <TrendCanvas drawing={drawing} />
    </div>
  );
}

interface Row {
  readonly channel: CarChannel;
  readonly name: string;
  readonly unit: string;
  readonly scale: Scale;
  readonly digits?: number;
  /** For what goes up and down with the throttle. */
  readonly perLap?: 'highest' | 'average';
}

const ENGINE: readonly Row[] = [
  { channel: 'engineTempCelsius', name: 'Water', unit: '\u00b0C', scale: { least: 20 } },
  { channel: 'engineOilTempCelsius', name: 'Oil', unit: '\u00b0C', scale: { least: 20 } },
  {
    channel: 'engineOilPressureKpa',
    name: 'Oil pressure',
    unit: 'kPa',
    scale: { least: 100 },
    perLap: 'average',
  },
  { channel: 'fuelPressureKpa', name: 'Fuel pressure', unit: 'kPa', scale: { least: 20 } },
  {
    channel: 'turboPressureBar',
    name: 'Turbo',
    unit: 'bar',
    scale: { least: 0.5 },
    digits: 1,
    perLap: 'highest',
  },
  { channel: 'batteryStateOfChargePercent', name: 'Battery', unit: '%', scale: { least: 20 } },
  { channel: 'virtualEnergyLeftMj', name: 'Virtual energy', unit: 'MJ', scale: { least: 50 } },
];

/** The measurements of the engine that the car has ever reported. */
export function Engine() {
  const samples = useCar(useRaceSession().selected);
  const shown = useMemo(
    () =>
      ENGINE.filter(({ channel }) => isKnown(samples, channel)).map((row) => ({
        ...row,
        drawing: trendOf(samples, row.channel, row.scale, row.perLap),
      })),
    [samples],
  );
  if (shown.length === 0) {
    return <Missing name="Engine" samples={samples} />;
  }

  return (
    <div className="car-chart">
      <h2>Engine</h2>
      <dl className="car-rows">
        {shown.map(({ channel, name, unit, digits = 0, drawing }) => {
          const now = latest(samples, channel);
          return (
            <div key={channel}>
              <dt>
                {name} <small>{unit}</small>
              </dt>
              <dd>
                <b>{formatNumber(Number.isNaN(now) ? null : now, digits)}</b>
              </dd>
              <TrendCanvas drawing={drawing} />
            </div>
          );
        })}
      </dl>
    </div>
  );
}

const offOr = (value: number) => (value === 0 ? 'Off' : value.toFixed(0));
const count = (value: number) => value.toFixed(0);

interface State {
  readonly channel: CarChannel;
  readonly name: string;
  readonly format: (value: number) => string;
  /** The most there can be of it. */
  readonly of?: CarChannel;
}

/** What the driver can change on the way. */
const SETTINGS: readonly State[] = [
  { channel: 'absSetting', name: 'ABS', format: offOr },
  { channel: 'tractionControlSetting', name: 'Traction control', format: offOr },
  // The simulator says how much of it is at the rear. Everybody speaks about the front.
  {
    channel: 'brakeBias',
    name: 'Brakes, front',
    format: (rear) => `${((1 - rear) * 100).toFixed(1)} %`,
  },
  { channel: 'engineMapSetting', name: 'Engine map', format: count },
  { channel: 'engineBrakeSetting', name: 'Engine braking', format: count },
  { channel: 'pushToPassAmountLeft', name: 'Push to pass left', format: count },
  { channel: 'drsActivationsLeft', name: 'DRS left', format: count },
];

const CONDITION: readonly State[] = [
  ...DAMAGE_PARTS.map(({ key, label }) => ({
    channel: key,
    name: label,
    format: (left: number) => `${Math.round((toCondition(left) ?? 0) * 100)} %`,
  })),
  { channel: 'incidentPoints', name: 'Incidents', format: count, of: 'maxIncidentPoints' },
];

/** What seldom changes: how it is, and how it was before the last change. */
function States({ name, states }: { name: string; states: readonly State[] }) {
  const samples = useCar(useRaceSession().selected);
  const shown = states.filter(({ channel }) => isKnown(samples, channel));
  if (shown.length === 0) {
    return <Missing name={name} samples={samples} />;
  }

  return (
    <div className="car-chart">
      <h2>{name}</h2>
      <dl className="car-states">
        {shown.map(({ channel, name, format, of }) => {
          const most = of === undefined ? Number.NaN : latest(samples, of);
          const now = latest(samples, channel);
          const change = lastChange(samples, channel);
          return (
            <div key={channel}>
              <dt>{name}</dt>
              <dd>
                <b>
                  {Number.isNaN(now) ? NOT_REPORTED : format(now)}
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

export const Settings = () => <States name="Settings" states={SETTINGS} />;
export const Condition = () => <States name="Condition" states={CONDITION} />;
