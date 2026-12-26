import { createContext, useContext } from 'react';
import type { CarReport } from './raceReport';

/** One stored session with a driver chosen, as every chart about it sees it. */
export interface StoredRace {
  readonly isRace: boolean;
  /** Whether the other cars were saved. Otherwise only the own car is here, with its lap times alone. */
  readonly timing: boolean;
  /** In the order of the result. There is always at least one. */
  readonly cars: readonly CarReport[];
  /** How each car is labelled where a whole name has no room. */
  readonly names: ReadonlyMap<string, string>;
  /** The number of each class. Empty when all are in the same one. */
  readonly classes: ReadonlyMap<string, number>;
  /** Not among the cars when the timing did not have it. Then only its own laps are known. */
  readonly driver: CarReport;
  readonly select: (key: string) => void;
}

export const StoredRaceContext = createContext<StoredRace | null>(null);

export function useStoredRace(): StoredRace {
  const race = useContext(StoredRaceContext);
  if (race === null) {
    throw new Error('useStoredRace must be used inside a StoredRaceContext.');
  }

  return race;
}
