import type { ComponentType, ReactNode } from 'react';
import type { StoredSessionData } from '../compare/storedSession';
import type { Chart, Without } from '../layout/catalogue';
import type { ReadyTab } from '../layout/TabStore';

/** What an app adds to a stored session from the telemetry of its own cars. */
export interface SimStored {
  readonly charts: readonly Chart<StoredSessionData>[];
  /** Ready-made tabs of those charts, after the shared ones. */
  readonly tabs: readonly ReadyTab[];
  /**
   * Around the charts of a tab. It loads what those of the app share, and tells its children why
   * they have nothing yet.
   */
  readonly Frame: ComponentType<{
    data: StoredSessionData;
    /** The lap that the charts are about. Null without any telemetry. */
    lap: number | null;
    onLap: (lap: number) => void;
    /** What the charts of the app have in the address. Only the app knows what it says. */
    settings: string | undefined;
    onSettings: (settings: string | undefined) => void;
    /** Whether any of the charts of the app are on screen. Nothing is loaded without one. */
    needed: boolean;
    children: (without: Without | null) => ReactNode;
  }>;
}
