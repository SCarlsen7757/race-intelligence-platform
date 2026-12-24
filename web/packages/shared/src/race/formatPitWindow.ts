import type { PitWindowState, PitWindowUnit } from '../live/contracts';

/** How a bound reads: `lap 12`, `minute 25`, or nothing at all when the unit is unknown. */
function formatBound(value: number | null | undefined, unit: PitWindowUnit): string | null {
  if (value == null) {
    return null;
  }

  // No unit means the number cannot be labelled, and a bare "12" beside a pit window is worse than
  // silence — a strategist reads it as whichever of lap or minute they were already thinking in.
  switch (unit) {
    case 'Laps':
      return `lap ${value}`;
    case 'Minutes':
      return `minute ${value}`;
    default:
      return null;
  }
}

/** The bounds phrase for a window: "lap 12 to lap 20", or half of it, or nothing. */
function formatRange(window: PitWindowState): string | null {
  const start = formatBound(window.start, window.unit);
  const end = formatBound(window.end, window.unit);

  if (start !== null && end !== null) {
    return `${start} to ${end}`;
  }

  return start ?? end;
}

/** The window in one line for a car, or null when the session has none or nothing is known of it. */
export function formatPitWindow(window: PitWindowState | null, served: boolean): string | null {
  if (window === null) {
    return null;
  }

  if (served) {
    return 'Mandatory stop served';
  }

  const range = formatRange(window);
  if (window.status === 'Unknown') {
    return range === null ? null : `Pit window, ${range}`;
  }

  const words = `Pit window ${window.status === 'Closed' ? 'closed' : 'open'}`;
  return range === null ? words : `${words}, ${range}`;
}
