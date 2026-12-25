import type { RaceSession } from './session';

export const NEEDS_COLLECTOR = 'Needs a driver with a collector';

/** Why a chart of the telemetry has nothing to show. */
export const needsCollector = ({ telemetry }: RaceSession): string | null =>
  telemetry ? null : NEEDS_COLLECTOR;
