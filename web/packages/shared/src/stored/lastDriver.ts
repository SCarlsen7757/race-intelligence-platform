import type { StoredDriver } from '../history/drivers';

const KEY = 'race-intelligence.driver';

/** Keeps who was chosen, for the next session that is opened in this browser. */
export function rememberDriver(name: string): void {
  try {
    localStorage.setItem(KEY, name);
  } catch {
    // The browser does not allow it, and then the first is shown.
  }
}

/** The one who was chosen last, if they sent data here, and otherwise the first who did. */
export function defaultDriver(drivers: readonly StoredDriver[]): StoredDriver {
  let last: string | null = null;
  try {
    last = localStorage.getItem(KEY);
  } catch {
    // As above.
  }

  return drivers.find(({ name }) => name === last) ?? drivers[0]!;
}
