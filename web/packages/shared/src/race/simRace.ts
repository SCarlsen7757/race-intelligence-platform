import type { ComponentType, ReactNode } from 'react';
import type { Chart } from '../layout/catalogue';
import type { ChartPart } from '../layout/parts';
import type { ReadyTab } from '../layout/TabStore';
import type { Happening } from './RaceBook';
import type { RaceSession } from './session';

/** Something about one driver that has its own place in a shared chart. */
export interface SimPart<Props> extends ChartPart {
  readonly Component: ComponentType<Props & { driverKey: string }>;
}

/** What an app adds to the Race screen from its own cars. Each part is about one driver. */
export interface SimRace {
  /** Key numbers after the shared ones. They get the laps left, with the part of this one, if they are known. */
  readonly figures: readonly SimPart<{ lapsToGo: number | null }>[];
  /** List items for what is out of the ordinary, and nothing when all is well. */
  readonly warnings: readonly SimPart<object>[];
  /** Columns after the lap time. */
  readonly lapColumns: readonly ChartPart[];
  /** A hook with what is in those columns for one lap. */
  readonly useLapCells: (driverKey: string) => (column: string, lapNumber: number) => ReactNode;
  /** The kinds of what only the simulator knows has happened. */
  readonly happenings: readonly ChartPart[];
  /** A hook with what has. The list is the same until there is more. */
  readonly useHappenings: (driverKey: string) => readonly Happening[];
  /** Charts of its own, after the shared ones. */
  readonly charts: readonly Chart<RaceSession>[];
  /** Ready-made tabs, after the shared ones. */
  readonly tabs: readonly ReadyTab[];
}
