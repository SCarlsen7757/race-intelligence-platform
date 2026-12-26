import { createFileRoute } from '@tanstack/react-router';
import { RACE_ROUTE } from '@race-intelligence/shared/race/raceRoute.ts';
import { RaceView } from '@race-intelligence/shared/race/RaceView.tsx';
import { SimContext } from '@race-intelligence/shared/sim/sim.ts';
import { CLIENT_ONLY } from '../clientOnly';
import { RACEROOM } from '../sim';

/** One live session. `component` is written out, because that is how the build puts it in a file of its own. */
export const Route = createFileRoute('/rooms/$roomId')({
  ...CLIENT_ONLY,
  ...RACE_ROUTE,
  component: () => (
    <SimContext value={RACEROOM}>
      <RaceView />
    </SimContext>
  ),
});
