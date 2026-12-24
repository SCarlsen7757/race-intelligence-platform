import { useEffect, useState } from 'react';
import { fetchTiming } from '../history/client';
import type { CarTiming } from '../history/contracts';

/** Everybody's laps, fetched when they are first needed. Null while they are loading. */
export function useStoredTiming(
  sessionId: string,
  needed: boolean,
): { readonly cars: readonly CarTiming[] | 'failed' | null; readonly retry: () => void } {
  const [cars, setCars] = useState<readonly CarTiming[] | 'failed' | null>(null);

  useEffect(() => {
    if (!needed || cars !== null) {
      return;
    }

    const controller = new AbortController();
    fetchTiming(sessionId, controller.signal).then(setCars, () => {
      if (!controller.signal.aborted) {
        setCars('failed');
      }
    });

    return () => controller.abort();
  }, [sessionId, needed, cars]);

  return { cars, retry: () => setCars(null) };
}
