import { Link } from '@tanstack/react-router';
import { useAge } from '../format/useAge';
import type { LiveRoomSummary } from '../live/contracts';
import { sessionTypeName, useSim } from '../sim/sim';
import { trackLabel } from './trackLabel';

interface LiveSessionsProps {
  rooms: readonly LiveRoomSummary[];
  connected: boolean;
}

/** On its own, so that the clock redraws the age and not the table around it. */
function Age({ atUtc }: { atUtc: string }) {
  return <>{useAge(atUtc)}</>;
}

/** Every session being driven right now, and who is sending data from it. */
export function LiveSessions({ rooms, connected }: LiveSessionsProps) {
  const sim = useSim();

  return (
    <section aria-labelledby="live-sessions">
      <h2 id="live-sessions">Live now</h2>
      {rooms.length === 0 ? (
        <p>
          {connected
            ? 'Nobody is driving. A session appears here when a driver starts the collector.'
            : 'Waiting for the live service.'}
        </p>
      ) : (
        <table className="sessions__table">
          <thead>
            <tr>
              <th scope="col">Track</th>
              <th scope="col">Session</th>
              <th scope="col">Drivers sending data</th>
              <th scope="col" className="sessions__number">
                Cars
              </th>
              <th scope="col">Last data</th>
            </tr>
          </thead>
          <tbody>
            {rooms.map((room) => (
              <tr
                key={room.roomId}
                className={`sessions__row ${room.publishers.length === 0 ? 'sessions__row--idle' : ''}`}
              >
                <td className="sessions__track">
                  <Link
                    className="sessions__link"
                    to="/rooms/$roomId"
                    params={{ roomId: room.roomId }}
                  >
                    {trackLabel(room.trackName, room.layoutName)}
                  </Link>
                </td>
                <td>{sessionTypeName(sim, room.sessionType)}</td>
                <td>
                  {/* The hub keeps the session for a moment, so that a driver can come back to it. */}
                  {room.publishers.length === 0
                    ? 'Nobody. It closes soon.'
                    : room.publishers
                        .map((publisher) => publisher.driverName ?? publisher.clientName)
                        .join(', ')}
                </td>
                <td className="sessions__number">
                  {room.driverCount}
                  <span className="sessions__unit">
                    {room.driverCount === 1 ? ' car' : ' cars'}
                  </span>
                </td>
                <td>
                  <Age atUtc={room.lastUpdatedAtUtc} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </section>
  );
}
