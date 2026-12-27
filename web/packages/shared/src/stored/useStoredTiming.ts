import { useCallback, useEffect, useState } from 'react';
import { fetchTiming } from '../history/client';
import type { CarTiming } from '../history/contracts';

export interface StoredTiming {
  /** Null while they are loading, and without a session. */
  readonly cars: readonly CarTiming[] | 'failed' | null;
  /** Asks for them again. */
  readonly reload: () => void;
}

/** Everybody's laps. */
export function useStoredTiming(sessionId: string | null): StoredTiming {
  const [answer, setAnswer] = useState<{
    readonly of: string;
    readonly cars: readonly CarTiming[] | 'failed';
  } | null>(null);
  const cars = answer !== null && answer.of === sessionId ? answer.cars : null;

  useEffect(() => {
    if (sessionId === null || cars !== null) {
      return;
    }

    const controller = new AbortController();
    const settle = (found: readonly CarTiming[] | 'failed') => {
      if (!controller.signal.aborted) {
        setAnswer({ of: sessionId, cars: found });
      }
    };
    fetchTiming(sessionId, controller.signal).then(settle, () => settle('failed'));

    return () => controller.abort();
  }, [sessionId, cars]);

  return { cars, reload: useCallback(() => setAnswer(null), []) };
}
