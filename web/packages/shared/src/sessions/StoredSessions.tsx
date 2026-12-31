import { MaybeButton } from '../ui/MaybeButton';
import { TryAgain } from '../ui/TryAgain';
import { Link } from '@tanstack/react-router';
import { Fragment, useEffect, useLayoutEffect, useRef, useState } from 'react';
import { formatLapTime } from '../format/format';
import { fetchSessions, type FetchSessionsOptions } from '../history/client';
import type { StoredSession } from '../history/contracts';
import { driversOf, type StoredDriver } from '../history/drivers';
import { least } from '../race/least';
import type { RaceSearch } from '../race/raceRoute';
import { sessionTypeName, useSimBase } from '../sim/sim';
import { CarName } from './CarName';
import { TrackPicture } from './TrackPicture';
import { defaultDriver } from '../stored/lastDriver';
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

  const section = useRef<HTMLElement>(null);
  /** The links that were there when older ones were asked for. */
  const linksBefore = useRef<ReadonlySet<Element>>(null);
  const links = () => [...section.current!.querySelectorAll('a')];
  // Before the button can be pressed: later, it would forget the links of a press that came first.
  useLayoutEffect(() => {
    if (state === 'loading' || linksBefore.current === null) {
      return;
    }

    // Those were the last, and the button is gone.
    if (document.activeElement === document.body) {
      const before = linksBefore.current;
      const next =
        links().find((link) => !before.has(link) && link.closest('details:not([open])') === null) ??
        section.current!.querySelector('summary') ??
        links().at(-1);
      next?.focus({ preventScroll: true });
    }
    linksBefore.current = null;
  }, [state]);

  const loadMore = () => {
    linksBefore.current = new Set(links());
    setState('loading');
    void show(readPage(loaded));
  };

  return (
    <section ref={section} aria-labelledby="stored-sessions">
      <h2 id="stored-sessions">Stored</h2>
      {loaded !== null && <StoredTables sessions={loaded.sessions} />}
      {state === 'loading' && <p>Loading sessions…</p>}
      <p role="status">{state === 'failed' && 'The stored sessions could not be loaded.'}</p>
      {loaded === null
        ? state === 'failed' && <TryAgain retry={loadMore} />
        : loaded.next !== null && (
            <MaybeButton className="button" isPossible={state !== 'loading'} onClick={loadMore}>
              {state === 'failed' ? 'Try again' : 'Show older sessions'}
            </MaybeButton>
          )}
    </section>
  );
}

const isDriven = ({ recordings }: StoredSession) => recordings.some(({ lapCount }) => lapCount > 0);

function StoredTables({ sessions }: { sessions: readonly StoredSession[] }) {
  if (sessions.length === 0) {
    return <p>None</p>;
  }

  const driven = sessions.filter(isDriven);
  const empty = sessions.filter((session) => !isDriven(session));
  const days = Map.groupBy(driven, dayOf);

  return (
    <>
      {driven.length > 0 && (
        <table className="sessions__table">
          <caption className="visually-hidden">Stored sessions</caption>
          <thead>
            <tr>
              <th scope="col">Start</th>
              <th scope="col">Track</th>
              <th scope="col">Session</th>
              <th scope="col">Cars</th>
              <th scope="col">Drivers</th>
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
            <caption className="visually-hidden">Sessions without a finished lap</caption>
            <thead className="visually-hidden">
              <tr>
                <th scope="col">Start</th>
                <th scope="col">Track</th>
                <th scope="col">Session</th>
                <th scope="col">Drivers</th>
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
  const sim = useSimBase();
  const drivers = driversOf(session);
  const cars = new Map(drivers.map(({ carName, details }) => [carName, details]));
  const laps = Math.max(...drivers.map(({ lapCount }) => lapCount));
  const bestLapMs = least(...drivers.map((driver) => driver.bestLapMs));
  const fastest = drivers.find((driver) => driver.bestLapMs === bestLapMs);

  return (
    <tr className="sessions__row">
      <td>{timeOf(session)}</td>
      <th scope="row" className="sessions__track">
        <TrackPicture layoutId={session.layoutId} />
        <SessionLink session={session} />
      </th>
      <td>
        {sessionTypeName(sim, session.sessionType)}
        {!drivers.some(({ hasTelemetry }) => hasTelemetry) && (
          <span className="sessions__note"> No telemetry stored</span>
        )}
      </td>
      <td>
        {[...cars]
          .filter(([name]) => name !== undefined)
          .map(([name, details], i) => (
            <Fragment key={name}>
              {i > 0 && ', '}
              <CarName name={name!} details={details} />
            </Fragment>
          ))}
      </td>
      <td>
        <DriverNames drivers={drivers} />
      </td>
      <td className="sessions__number">
        {laps}
        <span className="sessions__unit">{laps === 1 ? ' lap' : ' laps'}</span>
      </td>
      <td className="sessions__number">
        {bestLapMs !== null && drivers.length > 1 && (
          <span className="sessions__note">{fastest!.name} </span>
        )}
        {bestLapMs === null ? 'None' : formatLapTime(bestLapMs)}
      </td>
    </tr>
  );
}

function EmptyRow({ session }: { session: StoredSession }) {
  const sim = useSimBase();

  return (
    <tr className="sessions__row">
      <td>
        {dayOf(session)}, {timeOf(session)}
      </td>
      <th scope="row" className="sessions__track">
        <TrackPicture layoutId={session.layoutId} />
        <SessionLink session={session} />
      </th>
      <td>{sessionTypeName(sim, session.sessionType)}</td>
      <td>
        <DriverNames drivers={driversOf(session)} />
      </td>
    </tr>
  );
}

function SessionLink({ session }: { session: StoredSession }) {
  const drivers = driversOf(session);

  return (
    <Link
      className="sessions__link"
      to="/sessions/$sessionId"
      params={{ sessionId: session.sessionId }}
      // Without it the page would find it out, and load the session twice.
      search={(): RaceSearch =>
        drivers.length > 1 ? { driver: defaultDriver(drivers).entryNumber } : {}
      }
    >
      {trackLabel(session.trackName, session.layoutName)}
    </Link>
  );
}

/** Once each. Somebody who had to begin again from the first lap is in the session twice. */
function DriverNames({ drivers }: { drivers: readonly StoredDriver[] }) {
  return [...Map.groupBy(drivers, ({ name }) => name)].map(([name, same], i) => (
    <Fragment key={name}>
      {i > 0 && ', '}
      <span className="sessions__name">{name}</span>
      {same.some(({ driverMismatch }) => driverMismatch) && (
        <span className="sessions__note"> (account not linked to the uploader)</span>
      )}
    </Fragment>
  ));
}
