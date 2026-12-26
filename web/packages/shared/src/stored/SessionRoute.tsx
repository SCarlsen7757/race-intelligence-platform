import { redirect, useLoaderData, useNavigate, useRouter, useSearch } from '@tanstack/react-router';
import { useCallback } from 'react';
import { parseCompareSearch, withChange } from '../compare/comparison';
import { loadDriver, recorderOf, type StoredSessionData } from '../compare/storedSession';
import { fetchSession } from '../history/client';
import { driversOf } from '../history/drivers';
import { parseTabSearch } from '../layout/useLayout';
import { Page, takeFocusNext } from '../ui/Page';
import { TryAgain } from '../ui/TryAgain';
import { defaultDriver } from './lastDriver';
import { SessionView, type SessionChange, type SessionSearch } from './SessionView';

const parseSearch = (search: Record<string, unknown>): SessionSearch => ({
  ...parseCompareSearch(search),
  ...parseTabSearch(search),
  ...(Number.isSafeInteger(search.driver) && { driver: search.driver as number }),
});

function SessionRoute() {
  const data = useLoaderData({ strict: false, select: (loaded) => loaded as StoredSessionData });
  const search = useSearch({ strict: false, select: (found) => found as SessionSearch });
  const navigate = useNavigate();
  const router = useRouter();
  const onSearch = useCallback(
    (change: SessionChange) =>
      void navigate({
        to: '.',
        search: (search: SessionSearch) => withChange(search, change),
        replace: true,
        resetScroll: false,
      }),
    [navigate],
  );

  const onMoved = useCallback(
    (recordingId: string) =>
      navigate({
        to: '/sessions/$sessionId',
        params: { sessionId: recordingId },
        search: (search: SessionSearch) => search,
        replace: true,
        // It can be the address that is here already, which only leads there when it is loaded again.
      }).then(() => router.invalidate()),
    [navigate, router],
  );

  return (
    <SessionView
      key={data.session.sessionId}
      data={data}
      search={search}
      onSearch={onSearch}
      onMoved={onMoved}
    />
  );
}

/** Also for a mistake while the page is drawn. For a session that does not exist the router has a page. */
function SessionProblem() {
  const router = useRouter();

  return (
    <Page title="The session could not be shown">
      <div className="compare__state">
        <TryAgain
          retry={() => {
            takeFocusNext();
            void router.invalidate();
          }}
        />
      </div>
    </Page>
  );
}

/**
 * The session and the driver that the address is about. When it leaves open who that is, it goes on to
 * one that says it, so that a link shows everybody the same.
 */
async function load({
  params: { sessionId: id },
  deps: { driver },
  location,
}: {
  params: { sessionId: string };
  deps: { driver: number | undefined };
  location: { search: object };
}) {
  const session = await fetchSession(id);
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

  return loadDriver(session, driver ?? drivers[0]!.entryNumber);
}

/** The route of one stored session, for an app to put in its tree with `sessionId` in the path. */
export const SESSION_ROUTE = {
  loaderDeps: ({ search }: { search: SessionSearch }) => ({ driver: search.driver }),
  loader: load,
  // Another lap is only another address for what is already here.
  shouldReload: ({ cause }: { cause: string }) => cause !== 'stay',
  validateSearch: parseSearch,
  component: SessionRoute,
  errorComponent: SessionProblem,
};
