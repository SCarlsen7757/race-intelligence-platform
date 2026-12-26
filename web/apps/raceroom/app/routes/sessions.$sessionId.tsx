import { createFileRoute } from '@tanstack/react-router';
import { SimContext } from '@race-intelligence/shared/sim/sim.ts';
import { SESSION_ROUTE } from '@race-intelligence/shared/stored/SessionRoute.tsx';
import { StoredScreen } from '@race-intelligence/shared/stored/StoredScreen.tsx';
import { CLIENT_ONLY } from '../clientOnly';
import { RACEROOM } from '../sim';

/** One stored session, its laps and how it went. */
export const Route = createFileRoute('/sessions/$sessionId')({
  ...CLIENT_ONLY,
  ...SESSION_ROUTE,
  component: () => (
    <SimContext value={RACEROOM}>
      <StoredScreen />
    </SimContext>
  ),
});
