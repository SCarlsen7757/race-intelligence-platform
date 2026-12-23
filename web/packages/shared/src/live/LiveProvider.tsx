import { useEffect, useState, type ReactNode } from 'react';
import { LiveConnection } from './connection';
import type { LiveStore } from './store';
import { LiveContext, type LiveContextValue } from './useLive';

interface LiveProviderProps {
  /** Makes the store. Called once; an app passes its own, which also reads its telemetry. */
  createStore: () => LiveStore;
  children: ReactNode;
}

/**
 * Owns the store and the socket for the lifetime of the app.
 *
 * Created in a lazy initialiser rather than at module scope so a test can mount several
 * independent instances, and so the socket is not opened merely by importing this file.
 */
export function LiveProvider({ createStore, children }: LiveProviderProps) {
  const [value] = useState<LiveContextValue>(() => {
    const store = createStore();
    return { store, connection: new LiveConnection(store) };
  });

  useEffect(() => {
    value.connection.connect();
    return () => value.connection.dispose();
  }, [value]);

  return <LiveContext.Provider value={value}>{children}</LiveContext.Provider>;
}
