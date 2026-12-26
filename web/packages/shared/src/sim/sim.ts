import { createContext, useContext, type ComponentType } from 'react';
import type { GuidePanelProps } from '../guide/GuidePanel';
import type { SimLaps } from '../compare/simLaps';
import type { SimRace } from '../race/simRace';
import type { SimStored } from '../stored/simStored';

/** What every page needs to know of the simulator, also the list of sessions, which has none of its charts. */
export interface SimBase {
  /** The key the collector and the hub use for this simulator. */
  gameKey: string;
  /** What a person calls it. */
  name: string;
  /** Names for the simulator's own raw session type codes, indexed by code. */
  sessionTypeNames: readonly string[];
  /** The raw session type that is a race. */
  raceSessionType: number;
  /** `GuidePanel` with the whole {@link SimDefinition}. When it cannot be loaded, the next call tries again. */
  loadGuidePanel: () => Promise<ComponentType<GuidePanelProps>>;
}

/**
 * What an app tells the shared code about its simulator.
 *
 * Shared code never names a game. Each app describes its own here and hands it over through
 * {@link SimContext}, around the screens that draw it. All its charts come with it.
 */
export interface SimDefinition extends SimBase {
  /** What its laps are made of, for the screen that compares them. */
  laps: SimLaps;
  /** What only its own cars report, for the Race screen. */
  race: SimRace;
  /** What only its own cars report, for a stored session. */
  stored: SimStored;
}

export const SimBaseContext = createContext<SimBase | null>(null);
export const SimContext = createContext<SimDefinition | null>(null);

export function useSimBase(): SimBase {
  const sim = useContext(SimBaseContext);
  if (sim === null) {
    throw new Error('useSimBase must be used inside a SimBaseContext.');
  }

  return sim;
}

export function useSim(): SimDefinition {
  const sim = useContext(SimContext);
  if (sim === null) {
    throw new Error('useSim must be used inside a SimContext.');
  }

  return sim;
}

/**
 * Names a session type.
 *
 * The code is the simulator's own and is passed through untranslated, so only the simulator can
 * name it. An unknown code gets no guess: a wrong name is worse than none.
 */
export function sessionTypeName(sim: SimBase, sessionType: number): string {
  return sim.sessionTypeNames[sessionType] ?? 'Session';
}
