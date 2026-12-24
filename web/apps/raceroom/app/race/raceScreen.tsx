import { useCallback, useMemo } from 'react';
import {
  formatNumber,
  formatSigned,
  NOT_REPORTED,
} from '@race-intelligence/shared/format/format.ts';
import { useStoreSlice } from '@race-intelligence/shared/live/useLive.ts';
import { Board } from '@race-intelligence/shared/race/Board.tsx';
import { BOARD } from '@race-intelligence/shared/race/charts.tsx';
import { Figure } from '@race-intelligence/shared/race/Figure.tsx';
import { needsCollector } from '@race-intelligence/shared/race/needsCollector.ts';
import { useRaceSession, type RaceSession } from '@race-intelligence/shared/race/session.ts';
import type { Happening } from '@race-intelligence/shared/race/RaceBook.ts';
import type { SimRace } from '@race-intelligence/shared/race/simRace.ts';
import type { Chart } from '@race-intelligence/shared/layout/catalogue.ts';
import { CAR_CHARTS, CAR_TAB } from '../car/charts';
import { DAMAGE_PARTS, toCondition } from '../car/damage';
import { modelFrom } from '../car/fuel';
import { WHEELS } from '../telemetry/contracts';
import { useLapSummaries, useRaceEvents, useRaceRoomStore, useSlowFrame } from '../telemetry/hooks';
import { STANDING_FLAGS } from '../telemetry/store';
import { BOARD_TAB } from './boardTab';
import { nearIncidentLimit } from './incidents';

/** Tenths are what the screen shows, so nothing finer has to draw it again. */
function useFuel(driverKey: string): number | null {
  const store = useRaceRoomStore();
  const read = useCallback(() => {
    const liters = store.frameFor(driverKey)?.fuelLeftLiters;
    return liters === undefined || !Number.isFinite(liters) ? null : Math.round(liters * 10) / 10;
  }, [store, driverKey]);

  return useStoreSlice(store, read);
}

function Fuel({ driverKey, lapsToGo }: { driverKey: string; lapsToGo: number | null }) {
  const left = useFuel(driverKey);
  const { burnPerLap } = modelFrom(useLapSummaries(driverKey));
  if (left === null) {
    return null;
  }

  const liters = `${formatNumber(left, 1)} L`;
  if (burnPerLap === null) {
    return <Figure name="Fuel">{liters}</Figure>;
  }

  const laps = left / burnPerLap;
  const detail = (
    <>
      {liters}
      <br />
      {formatNumber(burnPerLap, 2)} L a lap
    </>
  );

  return lapsToGo === null ? (
    <Figure name="Fuel for" detail={detail}>
      {formatNumber(laps, 1)} <small>laps</small>
    </Figure>
  ) : (
    <Figure name="Spare fuel" detail={detail}>
      {formatSigned(laps - lapsToGo, 1)} <small>laps</small>
    </Figure>
  );
}

/** The fuel as large as its pane. */
const BOARD_FUEL: Chart<RaceSession> = {
  ...BOARD,
  id: 'board-fuel',
  name: 'Spare fuel',
  about: 'How many laps the fuel lasts beyond the end, as large as there is room for.',
  missing: needsCollector,
  Component: function BoardFuel() {
    const { selected, lapsToGo } = useRaceSession();
    return useFuel(selected) === null ? (
      <p className="pane__missing">
        <b>Spare fuel</b> No telemetry yet
      </p>
    ) : (
      <Board>
        <Fuel driverKey={selected} lapsToGo={lapsToGo} />
      </Board>
    );
  },
};

function Warnings({ driverKey }: { driverKey: string }) {
  const sample = useSlowFrame(driverKey)?.message.sample;
  if (sample === undefined) {
    return null;
  }

  return (
    <>
      {STANDING_FLAGS.map(([key, name]) => (sample[key] ?? 0) > 0 && <li key={key}>{name}</li>)}
      {DAMAGE_PARTS.map(({ key, label }) => {
        const percent = Math.round((toCondition(sample[key]) ?? 1) * 100);
        return (
          percent < 100 && (
            <li key={key}>
              {label} {percent} %
            </li>
          )
        );
      })}
      {nearIncidentLimit(sample) && (
        <li>
          Incidents {sample.incidentPoints} of {sample.maxIncidentPoints}
        </li>
      )}
    </>
  );
}

/** The tyre with the least left, because that is the one that ends the stint. */
function mostWorn(wear: readonly (number | null)[] | null): string {
  const worst = Math.max(...(wear ?? []).map((gone) => gone ?? -1), -1);
  return worst < 0 ? NOT_REPORTED : `${WHEELS[wear!.indexOf(worst)]} ${Math.round(worst * 100)} %`;
}

function LapCells({ driverKey, lapNumber }: { driverKey: string; lapNumber: number }) {
  const lap = useLapSummaries(driverKey).find((summary) => summary.lapNumber === lapNumber);

  return (
    <>
      <td>{formatNumber(lap?.fuelUsedLiters, 2)}</td>
      <td>{formatNumber(lap?.fuelLeftLiters, 1)}</td>
      <td>{mostWorn(lap?.tyreWear ?? null)}</td>
    </>
  );
}

/** The sectors already say yellow, and DRS is used on every lap. */
const KNOWN_ELSEWHERE: readonly string[] = [
  'Yellow flag',
  'Green flag',
  'Chequered flag',
  'DRS engaged',
];

function useHappenings(driverKey: string): readonly Happening[] {
  const events = useRaceEvents(driverKey);
  return useMemo(
    () =>
      events
        .filter(({ label }) => !KNOWN_ELSEWHERE.includes(label))
        .map(({ at, lap, label }) => ({ at, lap, driverKey, what: label })),
    [events, driverKey],
  );
}

/** What RaceRoom adds to the Race screen. */
export const RACE_SCREEN: SimRace = {
  Figures: Fuel,
  Warnings,
  lapColumns: [
    { name: 'Used, L', about: 'Fuel used on the lap.' },
    { name: 'Left, L', about: 'Fuel in the tank at the end of the lap.' },
    {
      name: 'Most worn',
      about:
        'The tyre that has lost the most at the end of the lap: front (F) or rear (R), left (L) or right (R).',
    },
  ],
  LapCells,
  useHappenings,
  charts: [...CAR_CHARTS, BOARD_FUEL],
  tabs: [CAR_TAB, BOARD_TAB],
  about: [
    {
      name: 'Spare fuel',
      about:
        'How many laps the fuel lasts beyond the end of the race, at the average use of the last five laps. Below zero it does not last. Without an end to count to, it is the laps the fuel lasts.',
    },
    {
      name: 'Flags, damage, incidents',
      about:
        'Only shown when there is something. Flags are what this car is shown. Damage is how much is left of a part. Incidents appear from three quarters of the limit.',
    },
  ],
};
