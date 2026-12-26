import { GuidePanel, type GuidePanelProps } from '@race-intelligence/shared/guide/GuidePanel.tsx';
import { SimContext } from '@race-intelligence/shared/sim/sim.ts';
import { RACEROOM } from './sim';

/** The guide beside a page, with what it says about RaceRoom. */
export const RaceRoomGuide = (props: GuidePanelProps) => (
  <SimContext value={RACEROOM}>
    <GuidePanel {...props} />
  </SimContext>
);
