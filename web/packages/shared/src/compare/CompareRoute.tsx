import { useLoaderData, useNavigate, useSearch } from '@tanstack/react-router';
import { useCallback } from 'react';
import { CompareView } from './CompareView';
import {
  parseCompareSearch,
  withChange,
  type CompareChange,
  type CompareSearch,
} from './comparison';
import { loadStoredSession, type StoredSessionData } from './storedSession';

function CompareRoute() {
  const data = useLoaderData({ strict: false, select: (loaded) => loaded as StoredSessionData });
  const search = useSearch({ strict: false, select: (found) => found as CompareSearch });
  const navigate = useNavigate();
  const onSearch = useCallback(
    (change: CompareChange) =>
      void navigate({
        to: '.',
        search: (search: CompareSearch) => withChange(search, change),
        replace: true,
        resetScroll: false,
      }),
    [navigate],
  );

  return <CompareView key={data.session.sessionId} {...data} search={search} onSearch={onSearch} />;
}

/** The route of one stored session, for an app to put in its tree with `sessionId` in the path. */
export const COMPARE_ROUTE = {
  loader: ({ params }: { params: { sessionId: string } }) => loadStoredSession(params.sessionId),
  // Another lap is only another address for what is already here.
  shouldReload: ({ cause }: { cause: string }) => cause !== 'stay',
  validateSearch: parseCompareSearch,
  component: CompareRoute,
};
