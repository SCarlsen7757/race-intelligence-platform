import { Link } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { formatLapTime } from '../format/format';
import { fetchSessions, type FetchSessionsOptions } from '../history/client';
import type { StoredSession } from '../history/contracts';
import { sessionTypeName, useSim } from '../sim/sim';
import { trackLabel } from './trackLabel';

const DAY = new Intl.DateTimeFormat('en-GB', {
  weekday: 'long',
  day: 'numeric',
  month: 'long',
  year: 'numeric',
});
const TIME = new Intl.DateTimeFormat('en-GB', { hour: '2-digit', minute: '2-digit' });

const dayOf = (session: StoredSession) => DAY.format(new Date(session.startedAtUtc));
const timeOf = (session: StoredSession) => TIME.format(new Date(session.startedAtUtc));

type Cursor = Pick<FetchSessionsOptions, 'before' | 'beforeId'>;

interface Loaded {
  readonly sessions: readonly StoredSession[];
  /** Where the next page starts. Null on the last page. */
  readonly next: Cursor | null;
}

/** The page after what is already loaded, together with it. */
async function readPage(loaded: Loaded | null, signal?: AbortSignal): Promise<Loaded> {
  const page = await fetchSessions({
    ...loaded?.next,
    ...(signal === undefined ? {} : { signal }),
  });

  return {
    sessions: [...(loaded?.sessions ?? []), ...page.sessions],
    next:
      page.nextBefore === undefined
        ? null
        : {
            before: page.nextBefore,
            ...(page.nextBeforeId === undefined ? {} : { beforeId: page.nextBeforeId }),
          },
  };
}

/**
 * Every session that has been driven, newest first.
 *
 * It loads itself and not through the route, so that the live sessions beside it still work while
 * the read service is slow or down.
 */
export function StoredSessions() {
  const [loaded, setLoaded] = useState<Loaded | null>(null);
  const [state, setState] = useState<'loading' | 'ready' | 'failed'>('loading');

  const show = (page: Promise<Loaded>, signal?: AbortSignal) =>
    page.then(
      (next) => {
        if (signal?.aborted !== true) {
          setLoaded(next);
          setState('ready');
        }
      },
      () => {
        if (signal?.aborted !== true) {
          setState('failed');
        }
      },
    );

  useEffect(() => {
    const controller = new AbortController();
    void show(readPage(null, controller.signal), controller.signal);
    return () => controller.abort();
  }, []);

  const loadMore = () => {
    setState('loading');
    void show(readPage(loaded));
  };

  return (
    <section aria-labelledby="stored-sessions">
      <h2 id="stored-sessions">Stored</h2>
      {loaded !== null && <StoredTables sessions={loaded.sessions} />}
      <div role="status">
        {state === 'loading' && <p>Loading sessions…</p>}
        {state === 'failed' && <p>The stored sessions could not be loaded.</p>}
      </div>
      {state === 'failed' && (
        <button type="button" className="button" onClick={loadMore}>
          Try again
        </button>
      )}
      {state === 'ready' && loaded !== null && loaded.next !== null && (
        <button type="button" className="button" onClick={loadMore}>
          Show older sessions
        </button>
      )}
    </section>
  );
}

function StoredTables({ sessions }: { sessions: readonly StoredSession[] }) {
  if (sessions.length === 0) {
    return <p>Nothing is stored yet. A session appears here when a collector has uploaded it.</p>;
  }

  const driven = sessions.filter((session) => session.lapCount > 0);
  const empty = sessions.filter((session) => session.lapCount === 0);
  const days = Map.groupBy(driven, dayOf);

  return (
    <>
      {driven.length > 0 && (
        <table className="sessions__table">
          <thead>
            <tr>
              <th scope="col">Start</th>
              <th scope="col">Track</th>
              <th scope="col">Session</th>
              <th scope="col">Car</th>
              <th scope="col">Driver</th>
              <th scope="col" className="sessions__number">
                Laps
              </th>
              <th scope="col" className="sessions__number">
                Best valid lap
              </th>
            </tr>
          </thead>
          {[...days].map(([day, sessionsThatDay]) => (
            <tbody key={day}>
              <tr>
                <th scope="rowgroup" colSpan={7} className="sessions__day">
                  {day}
                </th>
              </tr>
              {sessionsThatDay.map((session) => (
                <StoredRow key={session.sessionId} session={session} />
              ))}
            </tbody>
          ))}
        </table>
      )}

      {empty.length > 0 && (
        <details>
          <summary>
            {empty.length} {empty.length === 1 ? 'session' : 'sessions'} without a finished lap
          </summary>
          <table className="sessions__table">
            <thead className="visually-hidden">
              <tr>
                <th scope="col">Start</th>
                <th scope="col">Track</th>
                <th scope="col">Session</th>
                <th scope="col">Driver</th>
              </tr>
            </thead>
            <tbody>
              {empty.map((session) => (
                <EmptyRow key={session.sessionId} session={session} />
              ))}
            </tbody>
          </table>
        </details>
      )}
    </>
  );
}

function StoredRow({ session }: { session: StoredSession }) {
  const sim = useSim();

  return (
    <tr className="sessions__row">
      <td>{timeOf(session)}</td>
      <td className="sessions__track">
        <SessionLink session={session} />
      </td>
      <td>
        {sessionTypeName(sim, session.sessionType)}
        {session.sampleCount === 0 && <span className="sessions__note"> No telemetry stored</span>}
      </td>
      <td>{session.carName}</td>
      <td>
        <DriverName session={session} />
      </td>
      <td className="sessions__number">
        {session.lapCount}
        <span className="sessions__unit">{session.lapCount === 1 ? ' lap' : ' laps'}</span>
      </td>
      <td className="sessions__number">
        {session.bestLapMs === undefined ? 'None' : formatLapTime(session.bestLapMs)}
      </td>
    </tr>
  );
}

function EmptyRow({ session }: { session: StoredSession }) {
  const sim = useSim();

  return (
    <tr className="sessions__row">
      <td>
        {dayOf(session)}, {timeOf(session)}
      </td>
      <td className="sessions__track">
        <SessionLink session={session} />
      </td>
      <td>{sessionTypeName(sim, session.sessionType)}</td>
      <td>
        <DriverName session={session} />
      </td>
    </tr>
  );
}

function SessionLink({ session }: { session: StoredSession }) {
  return (
    <Link
      className="sessions__link"
      to="/sessions/$sessionId"
      params={{ sessionId: session.sessionId }}
    >
      {trackLabel(session.trackName, session.layoutName)}
    </Link>
  );
}

function DriverName({ session }: { session: StoredSession }) {
  return (
    <>
      {/* The name used in that session, and not one the driver has changed to since. */}
      {session.playerName ?? session.driverName ?? 'Unknown driver'}
      {session.driverMismatch && (
        <span className="sessions__note"> with an account that is not linked to the uploader</span>
      )}
    </>
  );
}
