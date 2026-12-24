import type { RaceSession } from './session';

/** Why a chart of the telemetry has nothing to show. */
export const needsCollector = ({ telemetry }: RaceSession): string | null =>
  telemetry ? null : 'Needs a driver with a collector';
