import { useLoaderData, useNavigate, useRouter, useSearch } from '@tanstack/react-router';
import { useCallback } from 'react';
import { withChange } from '../compare/comparison';
import type { StoredSessionData } from '../compare/storedSession';
import { SessionView, type SessionChange, type SessionSearch } from './SessionView';

/** One stored session, with what `SESSION_ROUTE` has loaded. */
export function StoredScreen() {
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
