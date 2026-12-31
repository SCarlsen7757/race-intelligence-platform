import { Link, useNavigate, useParams, useSearch, type AnyRouter } from '@tanstack/react-router';
import { useCallback, useEffect, useMemo, useState } from 'react';
import { formatClock } from '../format/format';
import type { TowerRow, TowerSnapshotMessage } from '../live/contracts';
import {
  useConnected,
  useLive,
  useWhereRoomIs,
  useRace,
  useRooms,
  useSessionState,
  useTower,
} from '../live/useLive';
import { ReplayControls } from '../replay/ReplayControls';
import { driverKeyOf, entryNumberOf, replayIdOf } from '../replay/client';
import { useReplay } from '../replay/useReplay';
import { chartsFor, type Chart } from '../layout/catalogue';
import { EditButtons } from '../layout/EditButtons';
import { LayoutView } from '../layout/LayoutView';
import { TabRow } from '../layout/TabRow';
import { LAPS_TAB } from '../stored/charts';
import { useStoredCopy, type StoredCopy } from '../stored/useStoredCopy';
import { ClassList } from './ClassMark';
import { DriverPicker } from './DriverPicker';
import { leastOf, useLayout, useStacked, type Layout } from '../layout/useLayout';
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import { liveCharts } from './charts';
import { raceEnd, type RaceEnd } from './lapsToGo';
import type { RaceSearch } from './raceRoute';
import { RaceSessionProvider } from './RaceSessionProvider';
import type { RaceState } from './RaceTracker';
import { useRaceSession, type RaceSession } from './session';
import { LIVE_TABS } from './tabs';
import { useField } from './useField';

const NO_ROWS: readonly TowerRow[] = [];
const NO_DRIVERS: readonly string[] = [];
const NO_RECORDINGS: readonly string[] = [];

/** Timing comes ten times a second. This is more than a short network hiccup. */
const SILENT_AFTER_MS = 3000;

interface Choice {
  readonly roomId: string;
  readonly driver: string;
  /** Not when it is only the one to begin with. */
  readonly byHand: boolean;
}

/** One live session. What is on screen belongs to it, so another session starts afresh. The tabs are the window's. */
export function RaceView() {
  const { roomId } = useParams<AnyRouter, undefined, false>({ strict: false }) as {
    roomId: string;
  };

  const sim = useSim();
  const tabs = useMemo(() => [...LIVE_TABS, ...sim.race.tabs], [sim]);
  const layout = useLayout('live', tabs);
  const [choice, setChoice] = useState<Choice | null>(null);
  const whereIs = useWhereRoomIs();
  const movedTo = whereIs(roomId);
  const chosen = choice !== null && whereIs(choice.roomId) === movedTo ? choice : null;
  const choose = useCallback(
    (driver: string, byHand = true) => setChoice({ roomId, driver, byHand }),
    [roomId],
  );

  const navigate = useNavigate();
  useEffect(() => {
    if (movedTo !== roomId) {
      void navigate({
        to: '/rooms/$roomId',
        params: { roomId: movedTo },
        search: true,
        replace: true,
      } as never);
    }
  }, [movedTo, roomId, navigate]);

  return (
    <Room
      key={roomId}
      roomId={roomId}
      layout={layout}
      selected={chosen?.driver ?? null}
      byHand={chosen?.byHand === true}
      setSelected={choose}
    />
  );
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

/** Whether nothing newer than this timing has come for a while. It can have been old already when it came. */
function useSilent(tower: TowerSnapshotMessage | null, roomId: string): boolean {
  const [old, setOld] = useState<TowerSnapshotMessage | null>(null);
  // That of the session before says nothing about how old the timing of this one is.
  const age = tower?.roomId === roomId ? tower.ageSeconds : 0;
  const timeLeft = SILENT_AFTER_MS - age * 1000;
  useEffect(() => {
    const timer = setTimeout(() => setOld(tower), timeLeft);
    return () => clearTimeout(timer);
  }, [tower, timeLeft]);

  return tower !== null && (timeLeft <= 0 || old === tower);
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

/** What a session that has closed says about its stored one, as long as nothing leads there. */
const COPY_WORDS: Record<StoredCopy['is'], string> = {
  stored: '',
  storing: ', being stored',
  missing: ', and not stored',
  unreachable: ', and stored sessions cannot be reached',
};

function Room({
  roomId,
  layout,
  selected,
  byHand,
  setSelected,
}: {
  roomId: string;
  layout: Layout;
  selected: string | null;
  byHand: boolean;
  setSelected: (driver: string, byHand?: boolean) => void;
}) {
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
  const silent = useSilent(tower, roomId);
  const rows = tower !== null && tower.roomId === roomId ? tower.drivers : null;
  const field = useField(rows ?? NO_ROWS);
  const session = state !== null && state.roomId === roomId ? state : null;

  const { status: replay, change: changeReplay } = useReplay(
    open?.isReplay === true ? replayIdOf(roomId) : null,
  );

  const search: RaceSearch = useSearch({ strict: false });
  const wanted =
    replay !== null && search.driver !== undefined ? driverKeyOf(replay, search.driver) : null;
  // The wanted one can join later than the others.
  const joined = wanted !== null && rows?.some((row) => row.driverKey === wanted) === true;
  const first = byHand || rows === null ? null : joined ? wanted : (selected ?? firstDriver(rows));
  useEffect(() => {
    if (first !== null && first !== selected) {
      setSelected(first, false);
    }
  }, [first, selected, setSelected]);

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

  const charts = useMemo(() => liveCharts(sim), [sim]);
  const least = useMemo(() => leastOf(new Map(charts.map((chart) => [chart.id, chart]))), [charts]);
  const stacked = useStacked(layout, least);

  // The hub keeps a session for a moment after its last message.
  const ended = replay?.state === 'Ended' || replay?.state === 'Failed';
  const closed = ended || (room !== null && open === null);
  const isRace = room !== null && room.sessionType === sim.raceSessionType;
  // The game can stay on the results for minutes, and then the session is still open.
  // Once over is over, also when the only one who has finished leaves.
  const [finishedRoom, setFinishedRoom] = useState<string | null>(null);
  if (isRace && rows !== null && race?.flagged === true && finishedRoom !== roomId) {
    setFinishedRoom(roomId);
  }
  const over = closed || (room !== null && finishedRoom === roomId);
  const copy = useStoredCopy(over ? room!.recordingIds : NO_RECORDINGS, selected, closed);

  // Only a link from another game's dashboard leads here. Its cars could be named but not read.
  if (room !== null && room.gameKey !== sim.gameKey) {
    return (
      <Page title={`Not a ${sim.name} session`}>
        <p>This address belongs to another simulator&apos;s dashboard.</p>
      </Page>
    );
  }

  const shownCar = rows?.find((row) => row.driverKey === selected);
  const shown = selected === null || replay === null ? undefined : entryNumberOf(replay, selected);
  const closedText =
    room?.isReplay === true
      ? 'Replay ended'
      : `Session closed${copy === null ? '' : COPY_WORDS[copy.is]}`;
  const end = isRace ? raceEnd(session?.raceLength, store.raceClock()) : null;

  return (
    <Page
      title={room === null ? 'Session' : trackLabel(room.trackName, room.layoutName)}
      layoutId={room?.simLayoutId}
      {...(shownCar !== undefined && {
        car: {
          src: shownCar.simLiveryId == null ? null : sim.pictures.livery(shownCar.simLiveryId),
          alt: `The car of ${shownCar.displayName}`,
        },
      })}
      {...(room !== null && {
        tab: [
          trackLabel(room.trackName, room.layoutName),
          sessionTypeName(sim, room.sessionType),
          room.isReplay ? 'replay' : 'live',
        ].join(', '),
      })}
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
      guide="live"
      live
      fill={!stacked}
      row={
        <TabRow layout={layout} canEdit={!stacked}>
          <ClassList classes={field.classes} />
          {rows !== null && rows.length > 0 && selected !== null && (
            <DriverPicker rows={rows} selected={selected} onSelect={setSelected} />
          )}
        </TabRow>
      }
      stopped={closed ? closedText : silent ? 'No new timing' : null}
      links={
        <>
          {replay !== null && !closed && <ReplayControls status={replay} onChange={changeReplay} />}
          {replay !== null && (
            <Link
              to="/sessions/$sessionId"
              params={{ sessionId: replay.sessionId }}
              search={(): RaceSearch => ({
                tab: LAPS_TAB.id,
                ...(shown !== undefined && { driver: shown }),
              })}
              className="button"
            >
              Laps
            </Link>
          )}
          {copy?.is === 'stored' && (
            <Link
              to="/sessions/$sessionId"
              params={{ sessionId: copy.recordingId }}
              search={(): RaceSearch => ({ driver: copy.entryNumber })}
              className="button"
            >
              {isRace ? 'After the race' : 'After the session'}
            </Link>
          )}
          {!stacked && <EditButtons layout={layout} charts={charts} />}
        </>
      }
    >
      {rows === null || rows.length === 0 || race === null || selected === null ? (
        <p className="race__state">No timing yet</p>
      ) : (
        <RaceSessionProvider
          rows={rows}
          field={field}
          race={race}
          state={session}
          end={end}
          isRace={isRace}
          selected={selected}
          telemetry={telemetry}
          stale={!connected || closed || silent}
          select={setSelected}
        >
          <Charts layout={layout} charts={charts} stacked={stacked} />
        </RaceSessionProvider>
      )}
    </Page>
  );
}

function Charts({
  layout,
  charts,
  stacked,
}: {
  layout: Layout;
  charts: readonly Chart<RaceSession>[];
  stacked: boolean;
}) {
  const session = useRaceSession();

  return (
    <LayoutView
      layout={layout}
      charts={chartsFor(charts, session, 'live')}
      stacked={stacked}
      stale={session.stale}
    />
  );
}
