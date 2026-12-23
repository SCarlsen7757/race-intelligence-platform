import type { SimDefinition } from '@race-intelligence/shared/sim/sim.ts';
import { DEFAULT_WALL, PANELS } from './catalogue';
import { LAP_CHART_CHANNELS, StoredLapChart } from './history/StoredLapChart';

/** RaceRoom, as the shared code sees it. */
export const RACEROOM: SimDefinition = {
  gameKey: 'raceroom',
  name: 'RaceRoom',
  panels: PANELS,
  defaultWall: DEFAULT_WALL,
  // RaceRoom's own `session_type` codes, where 0 is practice.
  sessionTypeNames: ['Practice', 'Qualifying', 'Race', 'Warmup'],
  raceSessionType: 2,
  lapChart: { channels: LAP_CHART_CHANNELS, component: StoredLapChart },
};
