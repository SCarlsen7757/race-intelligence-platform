/**
 * Formatting for the timing tower.
 *
 * **One rule runs through all of it: absent is not zero.** The hub omits a value it was not given,
 * and every function here renders that as an em dash rather than a number. A gap of "—" tells a
 * race engineer the simulator did not report it; a gap of "0.0s" tells them the cars are level.
 * Those are different claims and only one of them is true.
 */

/** What every formatter here renders for a value the simulator did not report. */
export const NOT_REPORTED = '—';

const isMissing = (value: number | null | undefined): value is null | undefined =>
  value === null || value === undefined || Number.isNaN(value);

/** A lap or sector time as `m:ss.mmm`, or `ss.mmm` under a minute. */
export function formatLapTime(ms: number | null | undefined): string {
  if (isMissing(ms) || ms < 0) {
    return NOT_REPORTED;
  }

  const totalSeconds = ms / 1000;
  const minutes = Math.floor(totalSeconds / 60);
  const seconds = totalSeconds - minutes * 60;

  return minutes > 0 ? `${minutes}:${seconds.toFixed(3).padStart(6, '0')}` : seconds.toFixed(3);
}

/** A gap as `+1.234`, signed so the direction is unambiguous. */
export function formatGap(ms: number | null | undefined): string {
  if (isMissing(ms)) {
    return NOT_REPORTED;
  }

  const seconds = ms / 1000;
  return `${seconds >= 0 ? '+' : ''}${seconds.toFixed(3)}`;
}

/** A difference with its sign, which the colour beside it must never be alone in saying. */
export function formatSigned(value: number, decimals: number): string {
  const size = Math.abs(value).toFixed(decimals);
  return `${value < 0 && Number(size) !== 0 ? '\u2212' : '+'}${size}`;
}

/** A sector split, shown in seconds — nobody reads a sector as minutes. */
export function formatSector(ms: number | null | undefined): string {
  return isMissing(ms) || ms < 0 ? NOT_REPORTED : (ms / 1000).toFixed(3);
}

/** Metres per second as km/h, which is what a dashboard shows. */
export function formatSpeed(metersPerSecond: number | null | undefined): string {
  return isMissing(metersPerSecond) ? NOT_REPORTED : `${Math.round(metersPerSecond * 3.6)}`;
}

/**
 * A lap's average speed in metres per second — lap length over lap time.
 *
 * Returned in m/s rather than km/h so it goes through {@link formatSpeed} like every other speed on
 * screen, and a lap average cannot end up in different units from the live readout beside it.
 *
 * Null whenever either input is missing or nonsensical, which is the whole reason this is a function
 * rather than a division at the call site. A lap the hub timed as null, a layout no publisher
 * reported a length for, and RaceRoom's non-positive "unknown" length all have to produce no number
 * at all — a speed is the kind of figure that reads as authoritative, so an invented one is worse
 * here than a blank.
 */
export function averageLapSpeed(
  layoutLengthMeters: number | null | undefined,
  lapTimeMs: number | null | undefined,
): number | null {
  if (isMissing(layoutLengthMeters) || layoutLengthMeters <= 0) {
    return null;
  }

  if (isMissing(lapTimeMs) || lapTimeMs <= 0) {
    return null;
  }

  return layoutLengthMeters / (lapTimeMs / 1000);
}

/** A 0..1 fraction as a whole percentage. */
export function formatPercent(fraction: number | null | undefined): string {
  return isMissing(fraction) ? NOT_REPORTED : `${Math.round(fraction * 100)}%`;
}

export function formatNumber(value: number | null | undefined, digits = 0): string {
  return isMissing(value) ? NOT_REPORTED : value.toFixed(digits);
}

/** A gear, with the simulator's own encoding: -1 reverse, 0 neutral. */
export function formatGear(gear: number | null | undefined): string {
  if (isMissing(gear)) {
    return NOT_REPORTED;
  }

  if (gear < 0) {
    return 'R';
  }

  return gear === 0 ? 'N' : String(gear);
}

/**
 * Mirrors `PitLaneState`: where a car is in the act of pitting.
 *
 * Empty for a car on track, and for one whose simulator says nothing — a tower marks the exceptions,
 * so a blank status column reads as "running normally" and twenty rows of ON TRACK would read as
 * noise. The rungs that do appear are the ones worth glancing at mid-stint.
 */
export function formatPitLaneState(state: number): string {
  switch (state) {
    case 1:
      return 'PIT REQ';
    case 2:
      return 'PIT IN';
    case 3:
      return 'IN BOX';
    case 4:
      return 'PIT OUT';
    // In the pit lane, stage unknown — every simulator can say this much about every car.
    case 5:
      return 'PIT';
    default:
      return '';
  }
}

/**
 * Mirrors `PitStopStatus`: what the crew still has left to do.
 *
 * **Only meaningful while a stop is under way.** RaceRoom leaves the field at 0 — "two tyres
 * unserved" — for cars that are not pitting and never will be this session, so rendering it
 * unconditionally puts PIT 2T against a full field of cars lapping in practice. The caller decides
 * whether a stop is happening; this only names it.
 */
export function formatPitStopStatus(status: number): string {
  switch (status) {
    case 0:
      return '2T LEFT';
    case 1:
      return '4T LEFT';
    case 2:
      return 'SERVED';
    default:
      return '';
  }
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
