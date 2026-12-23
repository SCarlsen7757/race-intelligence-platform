import { createContext, useContext } from 'react';
import type { SimLaps } from '../compare/simLaps';
import type { SimRace } from '../race/simRace';
import type { SimPanel } from '../wall/catalogue';

/**
 * What an app tells the shared code about its simulator.
 *
 * Shared code never names a game. Each app describes its own here and hands it over through
 * {@link SimContext}.
 */
export interface SimDefinition {
  /** The key the collector and the hub use for this simulator. */
  gameKey: string;
  /** What a person calls it. */
  name: string;
  /** Every widget this simulator's wall offers, from `definePanels`. */
  panels: readonly SimPanel[];
  /**
   * The widgets on a wall nobody has arranged yet, by id.
   *
   * Ids rather than placements: where they land follows from their size, which the catalogue knows.
   */
  defaultWall: readonly string[];
  /** Names for the simulator's own raw session type codes, indexed by code. */
  sessionTypeNames: readonly string[];
  /** The raw session type that is a race. */
  raceSessionType: number;
  /** What its laps are made of, for the screen that compares them. */
  laps: SimLaps;
  /** What only its own cars report, for the Race screen. */
  race: SimRace;
}

export const SimContext = createContext<SimDefinition | null>(null);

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
export function sessionTypeName(sim: SimDefinition, sessionType: number): string {
  return sim.sessionTypeNames[sessionType] ?? 'Session';
}
