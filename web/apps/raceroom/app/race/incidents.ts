import type { RaceRoomSample } from '../telemetry/channels.gen';

/**
 * The share of the limit at which the readout starts asking to be looked at.
 *
 * Three quarters, because the interesting moment is the one where the remaining budget stops being
 * enough to absorb an ordinary racing incident — not the moment the limit is reached, by which time
 * the warning has nothing left to warn about.
 */
const WARNING_FRACTION = 0.75;

/**
 * Reads the driver's incident count off the sample.
 *
 * **Absent is "not available", not "no incidents".** Zero is a real answer, and a clean sheet is
 * worth showing.
 */
export function toIncidentCount(value: number | undefined): number | null {
  if (value === undefined || Number.isNaN(value) || value < 0) {
    return null;
  }

  return value;
}

/**
 * Reads the server's incident limit, which most sessions do not have.
 *
 * Absent means offline, or a server that disqualifies nobody. Zero is rejected as well, and that is
 * the one place this differs from the count: a limit of zero would render as `4 / 0` and divide into
 * a meaningless ratio, so there is nothing it can usefully mean.
 */
export function toIncidentLimit(value: number | undefined): number | null {
  if (value === undefined || Number.isNaN(value) || value <= 0) {
    return null;
  }

  return value;
}

/** Whether a driver is close to the limit. Without a limit there is nothing to be close to. */
export function nearIncidentLimit(sample: RaceRoomSample | null): boolean {
  const points = toIncidentCount(sample?.incidentPoints);
  const limit = toIncidentLimit(sample?.maxIncidentPoints);
  return points !== null && limit !== null && points / limit >= WARNING_FRACTION;
}
