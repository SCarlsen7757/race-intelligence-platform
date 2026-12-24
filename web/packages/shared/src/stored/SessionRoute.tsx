import { useLoaderData, useNavigate, useSearch } from '@tanstack/react-router';
import { useCallback } from 'react';
import { parseCompareSearch, withChange } from '../compare/comparison';
import { loadStoredSession, type StoredSessionData } from '../compare/storedSession';
import { parseTabSearch } from '../layout/useLayout';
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

  return (
    <SessionView key={data.session.recordingId} {...data} search={search} onSearch={onSearch} />
  );
}

/**
 * The route of one stored session, for an app to put in its tree with `sessionId` in the path. The
 * list links to what one driver recorded, so it is the id of a recording.
 */
export const SESSION_ROUTE = {
  loader: ({ params }: { params: { sessionId: string } }) => loadStoredSession(params.sessionId),
  // Another lap is only another address for what is already here.
  shouldReload: ({ cause }: { cause: string }) => cause !== 'stay',
  validateSearch: parseSearch,
  component: SessionRoute,
};
