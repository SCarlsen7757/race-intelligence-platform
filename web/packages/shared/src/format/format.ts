/** **Absent is not zero.** A value that was not reported is a dash, and never a number. */

/** What every formatter here renders for a value the simulator did not report. */
export const NOT_REPORTED = '—';

const isMissing = (value: number | null | undefined): value is null | undefined =>
  value === null || value === undefined || Number.isNaN(value);

/** A lap or sector time as `m:ss.mmm`, or `ss.mmm` under a minute. */
export function formatLapTime(ms: number | null | undefined): string {
  if (isMissing(ms) || ms < 0) {
    return NOT_REPORTED;
  }

  // Rounded first, or it could be 60 seconds.
  const whole = Math.round(ms);
  const minutes = Math.floor(whole / 60_000);
  const seconds = (whole % 60_000) / 1000;

  return minutes > 0 ? `${minutes}:${seconds.toFixed(3).padStart(6, '0')}` : seconds.toFixed(3);
}

/** A difference with its sign, which the colour beside it must never be alone in saying. */
export function formatSigned(value: number, decimals: number): string {
  const size = Math.abs(value).toFixed(decimals);
  return `${value < 0 && Number(size) !== 0 ? '\u2212' : '+'}${size}`;
}

/** Such as a steering angle, which only has a sign when it is below zero. */
export const formatValue = (value: number, decimals: number): string =>
  formatSigned(value, decimals).replace('+', '');

/** The colour of a time difference in thousandths, as it is shown. No difference has none. */
export function tone(seconds: number): 'lost' | 'won' | undefined {
  return Number(seconds.toFixed(3)) === 0 ? undefined : seconds > 0 ? 'lost' : 'won';
}

/** A sector split, shown in seconds — nobody reads a sector as minutes. */
export function formatSector(ms: number | null | undefined): string {
  return isMissing(ms) || ms < 0 ? NOT_REPORTED : (ms / 1000).toFixed(3);
}

export function formatNumber(value: number | null | undefined, digits = 0): string {
  return isMissing(value) ? NOT_REPORTED : value.toFixed(digits);
}

/** Mirrors `DriverFinishStatus`. Empty for a car still running. */
export function formatFinishStatus(status: number): string {
  switch (status) {
    case 1:
      return 'FIN';
    case 2:
      return 'DNF';
    case 3:
      return 'DNQ';
    case 4:
      return 'DNS';
    case 5:
      return 'DSQ';
    default:
      return '';
  }
}

/** How long ago a timestamp was, for the room list's "last seen". */
export function formatAge(isoUtc: string, now: number = Date.now()): string {
  const elapsedMs = now - Date.parse(isoUtc);
  if (!Number.isFinite(elapsedMs) || elapsedMs < 0) {
    return 'now';
  }

  const seconds = Math.floor(elapsedMs / 1000);
  if (seconds < 5) {
    return 'now';
  }

  if (seconds < 60) {
    return `${seconds}s ago`;
  }

  const minutes = Math.floor(seconds / 60);
  return minutes < 60 ? `${minutes}m ago` : `${Math.floor(minutes / 60)}h ago`;
}

/** Time left or passed, in whole seconds: 4:05, or 1:04:05. */
export function formatClock(seconds: number): string {
  const whole = Math.max(0, Math.round(seconds));
  const hours = Math.floor(whole / 3600);
  const minutes = Math.floor(whole / 60) % 60;
  const rest = String(whole % 60).padStart(2, '0');

  return hours > 0 ? `${hours}:${String(minutes).padStart(2, '0')}:${rest}` : `${minutes}:${rest}`;
}
