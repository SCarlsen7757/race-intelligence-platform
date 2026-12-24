import type { ComponentType } from 'react';
import type { Chart } from '../layout/catalogue';
import type { ReadyTab } from '../layout/TabStore';
import type { Happening } from './RaceBook';
import type { RaceSession } from './session';

/** Something on the Race screen, explained in the guide. */
export interface Explained {
  readonly name: string;
  readonly about: string;
}

/** What an app adds to the Race screen from its own cars. Each part is about one driver. */
export interface SimRace {
  /** Key numbers after the shared ones. It gets the laps left, with the part of this one, if they are known. */
  readonly Figures: ComponentType<{ driverKey: string; lapsToGo: number | null }>;
  /** List items for what is out of the ordinary, and nothing when all is well. */
  readonly Warnings: ComponentType<{ driverKey: string }>;
  /** Columns after the lap time. */
  readonly lapColumns: readonly Explained[];
  /** One cell for each of {@link lapColumns}. */
  readonly LapCells: ComponentType<{ driverKey: string; lapNumber: number }>;
  /** A hook with what only the simulator knows has happened to a driver. The list is the same until there is more. */
  readonly useHappenings: (driverKey: string) => readonly Happening[];
  /** Charts of its own, after the shared ones. */
  readonly charts: readonly Chart<RaceSession>[];
  /** Ready-made tabs, after the shared ones. */
  readonly tabs: readonly ReadyTab[];
  /** The figures and the warnings, for the guide. */
  readonly about: readonly Explained[];
}
