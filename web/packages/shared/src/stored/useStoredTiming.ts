import { useCallback, useEffect, useState } from 'react';
import { fetchTiming } from '../history/client';
import type { CarTiming } from '../history/contracts';

/** Everybody's laps. Null while they are loading. For a component that has the same session all the time. */
export function useStoredTiming(sessionId: string): {
  readonly cars: readonly CarTiming[] | 'failed' | null;
  /** Asks for them again. */
  readonly reload: () => void;
} {
  const [cars, setCars] = useState<readonly CarTiming[] | 'failed' | null>(null);

  useEffect(() => {
    if (cars !== null) {
      return;
    }

    const controller = new AbortController();
    fetchTiming(sessionId, controller.signal).then(setCars, () => {
      if (!controller.signal.aborted) {
        setCars('failed');
      }
    });

    return () => controller.abort();
  }, [sessionId, cars]);

  return { cars, reload: useCallback(() => setCars(null), []) };
}
