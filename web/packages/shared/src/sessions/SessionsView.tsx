import { useEffect, useMemo } from 'react';
import { useConnected, useLive, useRooms } from '../live/useLive';
import { useSimBase } from '../sim/sim';
import { Page } from '../ui/Page';
import { LiveSessions } from './LiveSessions';
import { StoredSessions } from './StoredSessions';

/**
 * The way in: what is being driven now, and what has been driven.
 *
 * The hub serves every simulator, and this list is only for this app's own.
 */
export function SessionsView() {
  const { connection } = useLive();
  const { gameKey, name } = useSimBase();
  const allRooms = useRooms();
  const rooms = useMemo(
    () => allRooms.filter((room) => room.gameKey === gameKey),
    [allRooms, gameKey],
  );
  const connected = useConnected();

  // Whoever comes back to the list stops receiving the session they left.
  useEffect(() => {
    connection.watchRoom(null);
  }, [connection]);

  return (
    <Page title="Sessions" details={name} back={false} guide="sessions" live>
      <div className="sessions">
        <LiveSessions rooms={rooms} connected={connected} />
        <StoredSessions />
      </div>
    </Page>
  );
}
