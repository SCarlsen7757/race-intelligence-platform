import { useSlowFrame } from '../telemetry/hooks';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import { nearIncidentLimit, toIncidentCount, toIncidentLimit } from '../race/incidents';
import type { SimPanelProps } from './props';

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
