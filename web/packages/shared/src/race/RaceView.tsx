import { Link, useParams, type AnyRouter } from '@tanstack/react-router';
import { useEffect, useMemo, useState } from 'react';
import { formatClock } from '../format/format';
import type { SessionStateMessage, TowerRow } from '../live/contracts';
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
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim } from '../sim/sim';
import { formatPitWindow } from '../tower/PitWindowBanner';
import { Page } from '../ui/Page';
import { CircleOfDoom, RejoinList } from './CircleOfDoom';
import { GapChart } from './GapChart';
import { KeyFigures } from './KeyFigures';
import { LapsDriven } from './LapsDriven';
import { lapsToGo, lapsToLine, raceEnd, type RaceEnd } from './lapsToGo';
import { LiveLap } from './LiveLap';
import { carClasses, shortNames } from './names';
import type { RaceState } from './RaceTracker';
import { rejoin } from './rejoin';
import { standings, type Standing } from './standings';
import { usualLoss } from './stopLoss';
import { TimingTable } from './TimingTable';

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
  const [tab, setTab] = useState<'timing' | 'driver'>('timing');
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
        <Race
          rows={rows}
          race={race}
          session={session}
          end={end}
          isRace={isRace}
          selected={selected}
          telemetry={telemetry}
          stale={!connected || closed || silent}
          tab={tab}
          onTab={setTab}
          onSelect={setSelected}
        />
      )}
    </Page>
  );
}

interface RaceProps {
  rows: readonly TowerRow[];
  race: RaceState;
  session: SessionStateMessage | null;
  end: RaceEnd | null;
  isRace: boolean;
  selected: string;
  telemetry: boolean;
  stale: boolean;
  tab: 'timing' | 'driver';
  onTab: (tab: 'timing' | 'driver') => void;
  onSelect: (driverKey: string) => void;
}

function Race(props: RaceProps) {
  const { rows, race, session, end, isRace, selected, telemetry, stale, tab, onTab, onSelect } =
    props;
  const table = standings(rows, race);
  const driver = table.find(({ row }) => row.driverKey === selected);

  // Only who is in the session decides these, and not how they are doing.
  const field = rows
    .map((row) => `${row.driverKey}\t${row.displayName}\t${row.simCarClassId ?? ''}`)
    .sort()
    .join('\n');
  const { names, classes } = useField(field);

  const [typed, setTyped] = useState('');
  const measured = usualLoss(race.stops, driver?.row.simCarClassId ?? null);
  const loss = typed === '' ? (measured?.seconds ?? null) : Number(typed);
  // After the flag there is no stop to plan, and the finished cars are not there to compare with.
  const canStop = isRace && !race.flagged;
  const exit = canStop && loss !== null ? rejoin(race.cars, selected, loss) : null;
  const toGo = race.flagged
    ? lapsToLine(driver?.car ?? null)
    : end === null
      ? null
      : lapsToGo(race.cars, selected, end);
  const unplaced = race.cars.filter((car) => car.share === null);
  const near = [exit?.ahead, exit?.behind].flatMap((next) =>
    next == null ? [] : [next.car.row.driverKey],
  );

  return (
    <div className="race" data-tab={tab} data-stale={stale}>
      <div className="race__tabs">
        {(['timing', 'driver'] as const).map((name) => (
          <button
            key={name}
            type="button"
            className="button"
            aria-pressed={tab === name}
            onClick={() => onTab(name)}
          >
            {name === 'timing' ? 'Timing' : 'Driver'}
          </button>
        ))}
      </div>

      <div className="race__timing">
        <TimingTable
          standings={table}
          classes={classes}
          selected={selected}
          near={near}
          isRace={isRace}
          onSelect={onSelect}
        />
      </div>

      <div className="race__figures">
        <Warnings driver={driver} session={session} telemetry={telemetry} />
        {driver === undefined ? (
          <p className="race__state">Not in the timing</p>
        ) : (
          <KeyFigures
            standings={table}
            race={race}
            driver={driver}
            classes={classes}
            toGo={toGo}
            end={end}
            isRace={isRace}
          />
        )}
      </div>

      <div className="race__lap">
        {telemetry && (
          <LiveLap
            key={selected}
            driverKey={selected}
            lengthMeters={session?.layoutLengthMeters ?? undefined}
          />
        )}
        {isRace && driver !== undefined && driver.car !== null && (
          <section>
            <h2>Gaps</h2>
            <GapChart race={race} standings={table} driver={driver} names={names} />
          </section>
        )}
      </div>

      <div className="race__doom doom">
        {canStop && (
          <div className="doom__stop">
            <label>
              Lost in a stop{' '}
              <input
                type="number"
                min={0}
                max={300}
                step={0.5}
                value={typed}
                placeholder={measured?.seconds.toFixed(1)}
                onChange={(event) => setTyped(event.target.value)}
              />{' '}
              s
            </label>
            <span>
              {typed !== ''
                ? 'typed in'
                : measured === null
                  ? 'no stop measured'
                  : `${measured.stops} ${measured.stops === 1 ? 'stop' : 'stops'} measured`}
            </span>
          </div>
        )}
        <CircleOfDoom
          cars={race.cars}
          driverKey={selected}
          names={names}
          classes={classes}
          rejoin={exit}
          lossSeconds={loss}
          byTime={race.byTime}
          // Old timing cannot say that the track is clear.
          flags={stale ? race.flags.filter(({ flag }) => flag === 'yellow') : race.flags}
        />
        {exit !== null && <RejoinList rejoin={exit} />}
        {unplaced.length > 0 && (
          <p className="race__state">
            No position: {unplaced.map((car) => car.row.displayName).join(', ')}
          </p>
        )}
      </div>

      <div className="race__laps">
        <LapsDriven
          driverKey={selected}
          telemetry={telemetry}
          stintFrom={driver?.car?.stintFrom ?? null}
        />
      </div>
    </div>
  );
}

/** Names and classes, from a text so that they only change when the field does. */
function useField(field: string) {
  return useMemo(() => {
    const rows = field.split('\n').map((line) => {
      const [driverKey = '', displayName = '', classId = ''] = line.split('\t');
      return { driverKey, displayName, simCarClassId: classId === '' ? null : classId };
    });

    return { names: shortNames(rows), classes: carClasses(rows) };
  }, [field]);
}

/** Only what is out of the ordinary, so most of the time there is nothing. */
function Warnings({
  driver,
  session,
  telemetry,
}: {
  driver: Standing | undefined;
  session: SessionStateMessage | null;
  telemetry: boolean;
}) {
  const { Warnings: SimWarnings } = useSim().race;
  const pitWindow = formatPitWindow(session?.pitWindow ?? null);

  return (
    <ul className="race__warnings" role="status">
      {pitWindow !== null && <li>{pitWindow}</li>}
      {(driver?.row.penaltyCount ?? 0) > 0 && <li>Penalty</li>}
      {telemetry && driver !== undefined && <SimWarnings driverKey={driver.row.driverKey} />}
    </ul>
  );
}
