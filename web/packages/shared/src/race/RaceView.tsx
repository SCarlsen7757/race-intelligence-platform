import { Link, useParams, type AnyRouter } from '@tanstack/react-router';
import { useEffect, useMemo, useState } from 'react';
import { formatClock } from '../format/format';
import type { TowerRow } from '../live/contracts';
import {
  useConnected,
  useLive,
  useRace,
  useRooms,
  useSessionState,
  useTower,
} from '../live/useLive';
import { ReplayControls } from '../replay/ReplayControls';
import { replayIdOf } from '../replay/client';
import { useReplay } from '../replay/useReplay';
import type { Chart } from '../layout/catalogue';
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import { RACE_CHARTS, type RaceChartId } from './charts';
import { raceEnd, type RaceEnd } from './lapsToGo';
import { RaceSessionProvider } from './RaceSessionProvider';
import type { RaceState } from './RaceTracker';
import { useRaceSession, type RaceSession } from './session';

const NO_DRIVERS: readonly string[] = [];

/** Timing comes ten times a second. This is more than a short network hiccup. */
const SILENT_AFTER_MS = 3000;

/** One live session. What is on screen belongs to it, so another session starts afresh. */
export function RaceView() {
  const { roomId } = useParams<AnyRouter, undefined, false>({ strict: false }) as {
    roomId: string;
  };

  return <Room key={roomId} roomId={roomId} />;
}

/**
 * The driver to begin with: one with telemetry, or else the leader.
 *
 * By key among those with telemetry, so that everybody who opens the session sees the same one.
 */
function firstDriver(rows: readonly TowerRow[]): string | null {
  const keys = rows.filter((row) => row.tier === 'Self').map((row) => row.driverKey);
  return keys.sort()[0] ?? rows[0]?.driverKey ?? null;
}

/** Whether nothing newer than this message has come for a while. */
function useSilent(message: unknown): boolean {
  const [old, setOld] = useState<unknown>(null);
  useEffect(() => {
    const timer = setTimeout(() => setOld(message), SILENT_AFTER_MS);
    return () => clearTimeout(timer);
  }, [message]);

  return message !== null && old === message;
}

/** How far the race is, by the leader. */
function progressText(
  rows: readonly TowerRow[],
  race: RaceState | null,
  end: RaceEnd | null,
): string {
  if (race?.flagged === true) {
    return 'finished';
  }

  const lap = (rows[0]?.completedLaps ?? 0) + 1;
  if (end === null) {
    return `lap ${lap}`;
  }

  return 'laps' in end
    ? `lap ${Math.min(lap, end.laps)} of ${end.laps}`
    : `lap ${lap}, ${formatClock(end.secondsRemaining)} left`;
}

function Room({ roomId }: { roomId: string }) {
  const { store, connection } = useLive();
  const sim = useSim();
  const open = useRooms().find((candidate) => candidate.roomId === roomId) ?? null;
  // The hub closes a session soon after the last collector has left. What it was is still true.
  const [room, setRoom] = useState(open);
  if (open !== null && open !== room) {
    setRoom(open);
  }
  const tower = useTower();
  const race = useRace();
  const state = useSessionState();
  const connected = useConnected();
  const silent = useSilent(tower);
  const rows = tower !== null && tower.roomId === roomId ? tower.drivers : null;
  const session = state !== null && state.roomId === roomId ? state : null;

  const { status: replay, change: changeReplay } = useReplay(
    open?.isReplay === true ? replayIdOf(roomId) : null,
  );

  const [selected, setSelected] = useState<string | null>(null);
  if (selected === null && rows !== null && rows.length > 0) {
    setSelected(firstDriver(rows));
  }

  const telemetry = rows?.some((row) => row.driverKey === selected && row.tier === 'Self') === true;
  const followed = useMemo(
    () => (selected !== null && telemetry ? [selected] : NO_DRIVERS),
    [selected, telemetry],
  );

  // A driver key only means something in a room, so watching the room has to be said first.
  useEffect(() => connection.watchRoom(roomId), [connection, roomId]);
  useEffect(() => connection.focusDrivers(followed), [connection, followed]);
  useEffect(() => {
    if (selected === null) {
      return;
    }

    connection.subscribeLapHistory(selected);
    return () => connection.unsubscribeLapHistory(selected);
  }, [connection, selected]);

  // Only a link from another game's dashboard leads here. Its cars could be named but not read.
  if (room !== null && room.gameKey !== sim.gameKey) {
    return (
      <Page title={`Not a ${sim.name} session`}>
        <p>This address belongs to another simulator&apos;s dashboard.</p>
      </Page>
    );
  }

  // The hub keeps a session for a moment after its last message.
  const ended = replay?.state === 'Ended' || replay?.state === 'Failed';
  const closed = ended || (room !== null && open === null);
  const closedText = room?.isReplay === true ? 'Replay ended' : 'Session closed';
  const isRace = room !== null && room.sessionType === sim.raceSessionType;
  const end = isRace ? raceEnd(session?.raceLength, store.raceClock()) : null;

  return (
    <Page
      title={room === null ? 'Session' : trackLabel(room.trackName, room.layoutName)}
      details={
        room !== null &&
        [
          sessionTypeName(sim, room.sessionType),
          room.isReplay && (replay?.state === 'Paused' ? 'replay paused' : 'replay'),
          isRace && rows !== null && progressText(rows, race, end),
        ]
          .filter(Boolean)
          .join(', ')
      }
      guide="race"
      live
      stopped={closed ? closedText : silent ? 'No new timing' : null}
      links={
        <>
          {replay !== null && !closed && <ReplayControls status={replay} onChange={changeReplay} />}
          {replay !== null && (
            <Link
              to="/sessions/$sessionId"
              params={{ sessionId: replay.sessionId }}
              className="button"
            >
              Laps
            </Link>
          )}
          <Link to="/rooms/$roomId/wall" params={{ roomId }} className="button">
            Pit wall
          </Link>
        </>
      }
    >
      {rows === null || rows.length === 0 || race === null || selected === null ? (
        <p className="race__state" role="status">
          No timing yet
        </p>
      ) : (
        <RaceSessionProvider
          rows={rows}
          race={race}
          state={session}
          end={end}
          isRace={isRace}
          selected={selected}
          telemetry={telemetry}
          stale={!connected || closed || silent}
          select={setSelected}
        >
          <Race />
        </RaceSessionProvider>
      )}
    </Page>
  );
}

/** Where every chart has its place. */
function Race() {
  const session = useRaceSession();
  // A narrow screen has room for one of the two.
  const [tab, setTab] = useState<'timing' | 'driver'>('timing');
  const chart = (id: RaceChartId) => {
    const { missing, Component }: Chart<RaceSession> = RACE_CHARTS.find((it) => it.id === id)!;
    return (missing?.(session) ?? null) === null ? <Component /> : null;
  };
  const gaps = chart('gaps');

  return (
    <div className="race" data-tab={tab} data-stale={session.stale}>
      <div className="race__tabs">
        {(['timing', 'driver'] as const).map((name) => (
          <button
            key={name}
            type="button"
            className="button"
            aria-pressed={tab === name}
            onClick={() => setTab(name)}
          >
            {name === 'timing' ? 'Timing' : 'Driver'}
          </button>
        ))}
      </div>

      <div className="race__timing">{chart('timing')}</div>
      <div className="race__figures">{chart('figures')}</div>
      <div className="race__lap">
        {chart('running-lap')}
        {gaps !== null && (
          <section>
            <h2>Gaps</h2>
            {gaps}
          </section>
        )}
      </div>
      <div className="race__doom">{chart('circle-of-doom')}</div>
      <div className="race__laps">{chart('laps-driven')}</div>
    </div>
  );
}
