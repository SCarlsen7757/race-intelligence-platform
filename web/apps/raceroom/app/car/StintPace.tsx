import { useContext, useMemo, useState } from 'react';
import {
  formatLapTime,
  formatSigned,
  NOT_REPORTED,
} from '@race-intelligence/shared/format/format.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import { StoredRaceContext } from '@race-intelligence/shared/stored/session.ts';
import { useCarView } from './carView';
import {
  drawnOf,
  fuelCostOf,
  HIGHEST_FUEL_COST,
  readFuelCost,
  stintPaces,
  USUAL_FUEL_COST,
} from './pace';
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
  const pitVisits = useContext(StoredRaceContext)?.driver.pitVisits;
  const stints = useMemo(() => {
    const inPits = (pitVisits ?? []).flatMap(({ inLap, outLap }) => [inLap, outLap]);
    return samples.count === 0 ? [] : stintPaces(samples, laps, inPits, cost);
  }, [samples, laps, pitVisits, cost]);
  const drawing = useMemo(() => {
    const { dots, line } = drawnOf(stints);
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
  if (samples.count === 0) {
    return <Missing name="Stint pace" />;
  }

  const now = stints.flatMap((stint) => stint.laps).find(({ lap }) => lap === chosen);
  const seconds = (ms: number) => formatSigned(ms / 1000, 2);
  // Away from each other, so that it never looks as if zero is not between them.
  const likely = ([least, most]: readonly [number, number]) =>
    `${seconds(Math.floor(least / 10) * 10)} to ${seconds(Math.ceil(most / 10) * 10)}`;

  return (
    <div className="car-chart stint-pace fits">
      <h2>
        Stint pace <small>Calculated</small>
      </h2>
      <div className="car-chart__now">
        <b>{formatLapTime(now?.ms)}</b>
        <FuelCost cost={cost} onCost={onSettings} />
      </div>
      {drawing.dots.laps.length === 0 ? (
        <p className="pane__missing">No valid lap with its fuel recorded</p>
      ) : (
        <TrendCanvas drawing={drawing} onLap={onLap} />
      )}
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
              <td>{line === null ? NOT_REPORTED : likely(line.likelyMs)}</td>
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
  // What is being typed, which does not have to be a number yet. Then the last one that was is still used.
  const [typed, setTyped] = useState<string | null>(null);
  const isWrong = typed !== null && typed !== '' && fuelCostOf(typed) === null;

  return (
    <label className="stint-pace__cost">
      Fuel{' '}
      <input
        type="number"
        min={0}
        max={HIGHEST_FUEL_COST}
        step={0.01}
        value={typed ?? cost}
        aria-invalid={isWrong}
        onChange={({ target: { value, validity } }) => {
          setTyped(value);
          // While a number is not finished, such as after its point, there is no value either.
          if (value === '' ? !validity.badInput : fuelCostOf(value) !== null) {
            onCost(readFuelCost(value) === USUAL_FUEL_COST ? undefined : value);
          }
        }}
        onBlur={({ target: { value } }) => {
          setTyped(null);
          // Emptied from something that was no number, which is no change to React.
          if (value === '') {
            onCost(undefined);
          }
        }}
      />{' '}
      % per 10 L
    </label>
  );
}
