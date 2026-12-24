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

/** The window in one line, or null when the session has none. */
export function formatPitWindow(window: PitWindowState | null): string | null {
  if (window === null || window.status === 'Unavailable' || window.status === 'Disabled') {
    return null;
  }

  const range = formatRange(window);
  const words =
    window.status === 'Completed'
      ? 'Mandatory stop served'
      : `Pit window ${window.status === 'Closed' ? 'closed' : 'open'}`;

  return range === null || window.status === 'Completed' ? words : `${words}, ${range}`;
}
