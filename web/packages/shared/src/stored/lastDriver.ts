import type { StoredDriver } from '../history/drivers';

const KEY = 'race-intelligence.driver';

/** Keeps who was chosen, for the next session that is opened in this browser. */
export function rememberDriver({ driverId, name }: StoredDriver): void {
  try {
    localStorage.setItem(KEY, driverId ?? name);
  } catch {
    // The browser does not allow it, and then the first is shown.
  }
}

/** The one who was chosen last, if they have telemetry here, and otherwise the first who has. */
export function defaultDriver(drivers: readonly StoredDriver[]): StoredDriver {
  let last: string | null = null;
  try {
    last = localStorage.getItem(KEY);
  } catch {
    // As above.
  }

  const sampled = drivers.filter(({ sampleCount }) => sampleCount > 0);

  return (
    sampled.find(({ driverId, name }) => (driverId ?? name) === last) ?? sampled[0] ?? drivers[0]!
  );
}
