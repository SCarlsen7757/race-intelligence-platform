import type { ComponentType, ReactNode } from 'react';
import type { StoredSessionData } from '../compare/storedSession';
import type { Chart } from '../layout/catalogue';
import type { ReadyTab } from '../layout/TabStore';

/** What an app adds to a stored session from the telemetry of its own cars. */
export interface SimStored {
  readonly charts: readonly Chart<StoredSessionData>[];
  /** Ready-made tabs of those charts, after the shared ones. */
  readonly tabs: readonly ReadyTab[];
  /** Around the charts of one of those tabs. It loads what they share, and says so when it cannot. */
  readonly Frame: ComponentType<{
    data: StoredSessionData;
    /** The lap that the charts are about. */
    lap: number;
    onLap: (lap: number) => void;
    children: ReactNode;
  }>;
}
