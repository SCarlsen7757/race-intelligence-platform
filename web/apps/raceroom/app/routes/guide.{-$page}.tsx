import { createFileRoute } from '@tanstack/react-router';
import { GuideView } from '@race-intelligence/shared/guide/GuideView.tsx';
import { SimContext } from '@race-intelligence/shared/sim/sim.ts';
import { RACEROOM } from '../sim';

/** What everything on the other screens means, a page for each subject. */
export const Route = createFileRoute('/guide/{-$page}')({
  component: () => (
    <SimContext value={RACEROOM}>
      <GuideView />
    </SimContext>
  ),
});
