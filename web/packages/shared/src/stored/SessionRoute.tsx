import { redirect } from '@tanstack/react-router';
import { parseCompareSearch } from '../compare/comparison';
import { loadDriver, recorderOf } from '../compare/storedSession';
import { fetchSession } from '../history/client';
import { driversOf } from '../history/drivers';
import { parseTabSearch } from '../layout/useLayout';
import { PageProblem } from '../ui/PageProblem';
import { defaultDriver } from './lastDriver';
import type { SessionSearch } from './SessionView';

/** The router reads what looks like a number as one, and anything else in brackets as an object. */
const settingsOf = (value: unknown) =>
  typeof value === 'string' || typeof value === 'number' ? String(value) : '';

const parseSearch = (search: Record<string, unknown>): SessionSearch => ({
  ...parseCompareSearch(search),
  ...parseTabSearch(search),
  ...(Number.isSafeInteger(search.driver) && { driver: search.driver as number }),
  ...(search.settings !== undefined && { settings: settingsOf(search.settings) }),
});

/** Also for a mistake while the page is drawn. For a session that does not exist the router has a page. */
const SessionProblem = () => <PageProblem title="The session could not be shown" />;

/**
 * The session and the driver that the address is about. When it leaves open who that is, it goes on to
 * one that says it, so that a link shows everybody the same.
 */
async function load({
  params: { sessionId: id },
  deps: { driver },
  location,
  abortController: { signal },
}: {
  params: { sessionId: string };
  deps: { driver: number | undefined };
  location: { search: object };
  abortController: AbortController;
}) {
  const session = await fetchSession(id, signal);
  const { sessionId } = session;
  const show = (driver: number) =>
    redirect({
      to: '/sessions/$sessionId',
      params: { sessionId },
      search: { ...location.search, driver },
      replace: true,
    });

  // Of a recording, or of a session that has become part of this one. The cars had other numbers there.
  if (id.toLowerCase() !== sessionId) {
    return show(recorderOf(session, id));
  }

  const drivers = driversOf(session);
  if (driver === undefined && drivers.length > 1) {
    return show(defaultDriver(drivers).entryNumber);
  }

  return loadDriver(session, driver ?? drivers[0]!.entryNumber, signal);
}

/** The route of one stored session, for an app to put in its tree with `sessionId` in the path and
 * `StoredScreen` on it. */
export const SESSION_ROUTE = {
  loaderDeps: ({ search }: { search: SessionSearch }) => ({ driver: search.driver }),
  loader: load,
  // Another lap is only another address for what is already here.
  shouldReload: ({ cause }: { cause: string }) => cause !== 'stay',
  validateSearch: parseSearch,
  errorComponent: SessionProblem,
};
