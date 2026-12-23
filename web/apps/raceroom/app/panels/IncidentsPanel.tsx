import { useSlowFrame } from '../telemetry/hooks';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import type { SimPanelProps } from './props';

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

/**
 * Incident points, from the low-rate slow channel.
 *
 * A `Self`-tier readout by necessity: RaceRoom reports incident points at the root of the shared
 * block, for the car the simulator is running and for no other, so this belongs beside fuel, tyre
 * wear and damage rather than in a timing tower.
 *
 * Three states, and the difference between them is the whole point of the panel:
 *
 * - Count and limit both reported: `4 / 10`, the number that decides whether the race is finishable.
 * - Count only: `4`. Never `4 / -1`, and never `4 / 0` — an absent limit is not a limit of nothing.
 * - No count: says so. `0` would be the specific lie that the driver has a clean sheet.
 */
export function IncidentsPanel({ driverKey }: SimPanelProps) {
  const sample: RaceRoomSample | null = useSlowFrame(driverKey)?.message.sample ?? null;

  const points = toIncidentCount(sample?.incidentPoints);

  if (points === null) {
    return <p className="wall__unavailable">Nothing reported for this car yet.</p>;
  }

  const limit = toIncidentLimit(sample?.maxIncidentPoints);
  const nearLimit = nearIncidentLimit(sample);

  return (
    <p className={`incidents ${nearLimit ? 'incidents--critical' : ''}`}>
      <span className="incidents__count">{points}</span>
      {limit !== null && <span className="incidents__limit">/ {limit}</span>}
    </p>
  );
}
