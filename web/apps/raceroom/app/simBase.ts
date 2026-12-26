import type { SimBase } from '@race-intelligence/shared/sim/sim.ts';
import { lazyRouteComponent } from '@tanstack/react-router';

/** RaceRoom, as far as a page without its charts needs it. */
export const RACEROOM_BASE: SimBase = {
  gameKey: 'raceroom',
  name: 'RaceRoom',
  // RaceRoom's own `session_type` codes, where 0 is practice.
  sessionTypeNames: ['Practice', 'Qualifying', 'Race', 'Warmup'],
  raceSessionType: 2,
  GuidePanel: lazyRouteComponent(() => import('./RaceRoomGuide'), 'RaceRoomGuide'),
};
