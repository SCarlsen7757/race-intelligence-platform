import { createContext, useContext, type ComponentType } from 'react';
import type { GuidePanelProps } from '../guide/GuidePanel';
import type { SimLaps } from '../compare/simLaps';
import type { SimRace } from '../race/simRace';
import type { SimStored } from '../stored/simStored';

/** Addresses of the game's own pictures, by its own ids. Null when it cannot have one of it. */
export interface SimPictures {
  /** Drawn as high as a line of text, in a ring. So it has to be round. */
  carClass: (id: string) => string | null;
  /** Small for a list, and large for a screen with twice as many pixels. */
  layout: (id: string) => { readonly small: string; readonly large: string } | null;
  /** A car as it is painted, twice as wide as it is high. */
  livery: (id: string) => string | null;
  /** Of the car that a recording is from. Only the game's own code can read those details. */
  recorded: (details: unknown) => {
    readonly livery: string | null;
    readonly manufacturer: { readonly logo: string | null; readonly name: string | undefined };
  };
}

/** Several classes that count as one. Which ones do is up to whoever runs the server. */
export interface CarClassGroup {
  /** That of one of its classes. It is the same whoever is in the session. */
  readonly id: string;
  readonly name: string;
  /** How many classes are in it. With only one, it is that class with another name. */
  readonly size: number;
}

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
  /** What a class of cars is called. Undefined for one that is not known. */
  carClassName: (id: string) => string | undefined;
  /** The group that a class counts in. Undefined when it stands for itself. */
  carClassGroup: (id: string) => CarClassGroup | undefined;
  pictures: SimPictures;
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
