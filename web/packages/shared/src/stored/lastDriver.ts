import { isSameDriver, type StoredDriver } from '../history/drivers';

const KEY = 'race-intelligence.driver';

/** Keeps who was chosen, for the next session that is opened in this browser. */
export function rememberDriver({ driverId, name }: StoredDriver): void {
  try {
    localStorage.setItem(KEY, JSON.stringify({ driverId, name }));
  } catch {
    // The browser does not allow it, and then the first is shown.
  }
}

/** The one who was chosen last, if they have telemetry here, and otherwise the first who has. */
export function defaultDriver(drivers: readonly StoredDriver[]): StoredDriver {
  let last: Pick<StoredDriver, 'driverId' | 'name'> | null = null;
  try {
    last = JSON.parse(localStorage.getItem(KEY) ?? 'null') as typeof last;
  } catch {
    // As above.
  }

  const sampled = drivers.filter(({ sampleCount }) => sampleCount > 0);
  const chosen = last === null ? undefined : sampled.find((one) => isSameDriver(one, last));

  return chosen ?? sampled[0] ?? drivers[0]!;
}
