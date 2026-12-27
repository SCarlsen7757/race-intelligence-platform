import { useMemo, useState } from 'react';
import {
  formatLapTime,
  formatSigned,
  NOT_REPORTED,
} from '@race-intelligence/shared/format/format.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import { useCarView } from './carView';
import { HIGHEST_FUEL_COST, readFuelCost, stintPaces, USUAL_FUEL_COST } from './pace';
import { useStoredLaps, useStoredSettings } from './StoredCar';
import { rangeOf, viewOf, type Scale } from './trends';
import { Missing } from './WheelTrends';

const SCALE: Scale = { least: 1000, label: (value) => formatLapTime(value).slice(0, -2) };

/** The laps of every stint as if the tank had been empty, with a line through them. */
export function StintPace() {
  const { samples, lap: chosen, onLap } = useCarView();
  const laps = useStoredLaps();
  const { settings, onSettings } = useStoredSettings();
  const cost = readFuelCost(settings);
  const stints = useMemo(
    () => (samples.count === 0 ? [] : stintPaces(samples, laps, cost)),
    [samples, laps, cost],
  );
  const drawing = useMemo(() => {
    const paced = stints.flatMap((stint) => stint.laps);
    if (paced.length === 0) {
      return null;
    }

    // Each lap is in the middle of its place on the axis.
    const ends = stints.flatMap(({ laps: [first, ...others], line }) => {
      const last = others.at(-1);
      return line === null || last === undefined
        ? []
        : [first!.lap, last.lap, Number.NaN].map((lap) => ({
            lap: lap + 0.5,
            ms: line.startMs + line.perLapMs * lap,
          }));
    });
    const dots = { laps: paced.map(({ lap }) => lap + 0.5), values: paced.map(({ ms }) => ms) };
    const line = { laps: ends.map(({ lap }) => lap), values: ends.map(({ ms }) => ms) };
    return {
      line,
      dots,
      view: viewOf(samples),
      range: rangeOf([dots, line], SCALE),
      stops: samples.services.map((at) => samples.laps[at]!),
      named: true,
      ...(chosen !== undefined && { chosen }),
      ...(SCALE.label && { label: SCALE.label }),
    };
  }, [stints, samples, chosen]);
  if (drawing === null) {
    return <Missing name="Stint pace" />;
  }

  const now = stints.flatMap((stint) => stint.laps).find(({ lap }) => lap === chosen);
  const seconds = (ms: number) => formatSigned(ms / 1000, 2);

  return (
    <div className="car-chart stint-pace fits">
      <h2>
        Stint pace <small>Calculated</small>
      </h2>
      <div className="car-chart__now">
        <b>{formatLapTime(now?.ms)}</b>
        <FuelCost cost={cost} onCost={onSettings} />
      </div>
      <TrendCanvas drawing={drawing} onLap={onLap} />
      <table>
        <caption className="visually-hidden">Pace of each stint</caption>
        <thead>
          <tr>
            <th scope="col">Laps</th>
            <th scope="col">Pace</th>
            <th scope="col">Lost per lap, s</th>
            <th scope="col">Likely, s</th>
            <th scope="col">Varies, s</th>
          </tr>
        </thead>
        <tbody>
          {stints.map(({ from, to, paceMs, line }) => (
            <tr key={from}>
              <th scope="row">{from === to ? from : `${from} to ${to}`}</th>
              <td>{formatLapTime(paceMs)}</td>
              <td>{line === null ? NOT_REPORTED : seconds(line.perLapMs)}</td>
              <td>{line === null ? NOT_REPORTED : line.likelyMs.map(seconds).join(' to ')}</td>
              <td>{line === null ? NOT_REPORTED : (line.variesMs / 1000).toFixed(2)}</td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** What fuel costs, which can only be assumed. */
function FuelCost({ cost, onCost }: { cost: number; onCost: (cost: string | undefined) => void }) {
  // What is being typed, which does not have to be a number yet.
  const [typed, setTyped] = useState<string | null>(null);

  return (
    <label className="stint-pace__cost">
      Fuel{' '}
      <input
        type="number"
        min={0}
        max={HIGHEST_FUEL_COST}
        step={0.01}
        value={typed ?? cost}
        onChange={({ target: { value } }) => {
          setTyped(value);
          onCost(readFuelCost(value) === USUAL_FUEL_COST ? undefined : value);
        }}
        onBlur={() => setTyped(null)}
      />{' '}
      % per 10 L
    </label>
  );
}
