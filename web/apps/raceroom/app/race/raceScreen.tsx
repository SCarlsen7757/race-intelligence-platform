import { useCallback } from 'react';
import {
  formatNumber,
  formatSigned,
  NOT_REPORTED,
} from '@race-intelligence/shared/format/format.ts';
import { useStoreSlice } from '@race-intelligence/shared/live/useLive.ts';
import { Board } from '@race-intelligence/shared/race/Board.tsx';
import { BOARD } from '@race-intelligence/shared/race/charts.tsx';
import { Figure } from '@race-intelligence/shared/race/Figure.tsx';
import { ofTelemetry } from '@race-intelligence/shared/race/needsCollector.ts';
import { useRaceSession, type RaceSession } from '@race-intelligence/shared/race/session.ts';
import type { SimRace } from '@race-intelligence/shared/race/simRace.ts';
import type { Chart } from '@race-intelligence/shared/layout/catalogue.ts';
import { CAR_CHARTS, CAR_TAB } from '../car/charts';
import { DAMAGE_PARTS, toCondition } from '../car/damage';
import { modelFrom } from '../car/fuel';
import { WHEELS } from '../telemetry/contracts';
import { useLapSummaries, useHappenings, useRaceRoomStore, useSlowFrame } from '../telemetry/hooks';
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
    return <Figure name="Spare fuel">{NOT_REPORTED}</Figure>;
  }

  const liters = `${formatNumber(left, 1)} L`;
  if (burnPerLap === null) {
    return <Figure name="Fuel">{liters}</Figure>;
  }

  const laps = left / burnPerLap;
  const details = [liters, `${formatNumber(burnPerLap, 2)} L a lap`];

  return lapsToGo === null ? (
    <Figure name="Fuel for" details={details}>
      {formatNumber(laps, 1)} <small>laps</small>
    </Figure>
  ) : (
    <Figure name="Spare fuel" details={details}>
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
  ...ofTelemetry,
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

const STOP_REQUESTED = 1;

const useSample = (driverKey: string) => useSlowFrame(driverKey)?.message.sample;

const warning = (
  id: string,
  name: string,
  about: string,
  Component: SimRace['warnings'][number]['Component'],
) => ({ id, name, about, Component, fixed: true as const });

const WARNINGS: SimRace['warnings'] = [
  warning('stop-requested', 'Stop requested', 'The driver has asked the crew for a stop.', Stop),
  warning('flags', 'Flags', 'What this car is shown, such as blue or white.', Flags),
  warning('damage', 'Damage', 'How much is left of a part that is damaged.', Damage),
  warning('incidents', 'Incidents', 'From three quarters of the limit.', Incidents),
];

function Stop({ driverKey }: { driverKey: string }) {
  return useSample(driverKey)?.pitState === STOP_REQUESTED && <li>Stop requested</li>;
}

function Flags({ driverKey }: { driverKey: string }) {
  const sample = useSample(driverKey);
  return STANDING_FLAGS.map(([key, name]) => (sample?.[key] ?? 0) > 0 && <li key={key}>{name}</li>);
}

function Damage({ driverKey }: { driverKey: string }) {
  const sample = useSample(driverKey);
  return DAMAGE_PARTS.map(({ key, label }) => {
    const percent = Math.round((toCondition(sample?.[key]) ?? 1) * 100);
    return (
      percent < 100 && (
        <li key={key} aria-atomic="true">
          {label} {percent} %
        </li>
      )
    );
  });
}

function Incidents({ driverKey }: { driverKey: string }) {
  const sample = useSample(driverKey) ?? null;
  return (
    nearIncidentLimit(sample) && (
      <li aria-atomic="true">
        Incidents {sample!.incidentPoints} of {sample!.maxIncidentPoints}
      </li>
    )
  );
}

/** The tyre with the least left, because that is the one that ends the stint. */
function mostWorn(wear: readonly (number | null)[] | null): string {
  const worst = Math.max(...(wear ?? []).map((gone) => gone ?? -1), -1);
  return worst < 0 ? NOT_REPORTED : `${WHEELS[wear!.indexOf(worst)]} ${Math.round(worst * 100)} %`;
}

function useLapCells(driverKey: string) {
  const summaries = useLapSummaries(driverKey);

  return (column: string, lapNumber: number): string => {
    const lap = summaries.find((summary) => summary.lapNumber === lapNumber);
    switch (column) {
      case 'fuel-used':
        return formatNumber(lap?.fuelUsedLiters, 2);
      case 'fuel-left':
        return formatNumber(lap?.fuelLeftLiters, 1);
      default:
        return mostWorn(lap?.tyreWear ?? null);
    }
  };
}

/** What RaceRoom adds to the Race screen. */
export const RACE_SCREEN: SimRace = {
  figures: [
    {
      id: 'fuel',
      name: 'Spare fuel',
      about:
        'How many laps the fuel lasts beyond the end of the race, at the average use of the last five laps. Below zero it does not last. Without an end to count to, it is the laps the fuel lasts.',
      Component: Fuel,
    },
  ],
  warnings: WARNINGS,
  lapColumns: [
    { id: 'fuel-used', name: 'Used, L', about: 'Fuel used on the lap.', width: 62 },
    {
      id: 'fuel-left',
      name: 'Left, L',
      about: 'Fuel in the tank at the end of the lap.',
      width: 56,
    },
    {
      id: 'most-worn',
      name: 'Most worn',
      about:
        'The tyre that has lost the most at the end of the lap: front (F) or rear (R), left (L) or right (R).',
      width: 80,
    },
  ],
  useLapCells,
  happenings: [
    { id: 'flag', name: 'Flags', about: 'What the chosen driver is shown.', fixed: true },
    {
      id: 'push-to-pass',
      name: 'Push to pass',
      about: 'Whenever the chosen driver uses it.',
      fixed: true,
    },
    {
      id: 'incident',
      name: 'Incident points',
      about: 'Whenever the chosen driver gets some.',
      fixed: true,
    },
  ],
  useHappenings,
  charts: [...CAR_CHARTS, BOARD_FUEL],
  tabs: [CAR_TAB, BOARD_TAB],
};
