import { createContext, useContext } from 'react';
import type { LapRecord, SessionStateMessage } from '../live/contracts';
import type { RaceEnd } from './lapsToGo';
import type { RaceState } from './RaceTracker';
import type { Rejoin } from './rejoin';
import type { RunningLap } from './runningLap';
import type { Standing } from './standings';
import type { UsualLoss } from './stopLoss';

/**
 * One live session with a driver chosen, as every chart on the screen sees it.
 *
 * Worked out once for each timing update and not by the charts, so that they always agree, and so
 * that nothing is lost when one of them leaves the screen.
 */
export interface RaceSession {
  readonly race: RaceState;
  readonly state: SessionStateMessage | null;
  readonly isRace: boolean;
  /** Whether what is on screen is no longer true, because nothing new comes. */
  readonly stale: boolean;
  readonly standings: readonly Standing[];
  /** How each car is labelled where a whole name has no room. */
  readonly names: ReadonlyMap<string, string>;
  /** The number of each class. Empty when all are in the same one. */
  readonly classes: ReadonlyMap<string, number>;

  /** The key of the chosen driver, also after the car has left the timing. */
  readonly selected: string;
  readonly select: (driverKey: string) => void;
  /** Undefined when the chosen driver is not in the timing. */
  readonly driver: Standing | undefined;
  /** Whether the chosen driver has a collector. */
  readonly telemetry: boolean;
  /** Every lap the chosen driver has done. */
  readonly laps: readonly LapRecord[];
  /** The lap in progress. Null without telemetry. */
  readonly runningLap: RunningLap | null;

  readonly end: RaceEnd | null;
  /** Null outside a race, and when it is not known. */
  readonly lapsToGo: number | null;
  readonly stop: PlannedStop;
}

/** A stop by the chosen driver now. */
export interface PlannedStop {
  /** Whether there is one to plan: not outside a race, and not after the flag. */
  readonly possible: boolean;
  /** The seconds it costs as typed in, or nothing to use the measured ones. */
  readonly typed: string;
  readonly type: (seconds: string) => void;
  readonly measured: UsualLoss | null;
  readonly lossSeconds: number | null;
  readonly rejoin: Rejoin | null;
}

export const RaceSessionContext = createContext<RaceSession | null>(null);

export function useRaceSession(): RaceSession {
  const session = useContext(RaceSessionContext);
  if (session === null) {
    throw new Error('useRaceSession must be used inside a RaceSessionProvider.');
  }

  return session;
}
