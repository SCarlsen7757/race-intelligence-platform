import type { SimDefinition } from '@race-intelligence/shared/sim/sim.ts';
import { STORED_LAPS } from './laps/storedLaps';
import { STORED_CAR } from './car/storedCharts';
import { RACE_SCREEN } from './race/raceScreen';
import { RACEROOM_BASE } from './simBase';

/** RaceRoom, as the shared code sees it. */
export const RACEROOM: SimDefinition = {
  ...RACEROOM_BASE,
  laps: STORED_LAPS,
  race: RACE_SCREEN,
  stored: STORED_CAR,
};
