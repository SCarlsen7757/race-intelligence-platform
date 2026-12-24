import { useCallback, useEffect, useRef, useState } from 'react';
import { controlReplay, readReplay, type ReplayStatus } from './client';

/** Often enough to see soon that somebody else has paused it. */
const ASK_EVERY_MS = 2000;

/**
 * The state of the replay that a live session shows, and a way to change it.
 *
 * Asking also tells the service that somebody is watching. Without that it stops.
 */
export function useReplay(replayId: string | null) {
  const [status, setStatus] = useState<ReplayStatus | null>(null);
  // An answer that was asked for before a change does not know about it.
  const asked = useRef(0);

  const follow = useCallback((answer: Promise<ReplayStatus>) => {
    const mine = ++asked.current;
    return answer.then(
      (next) => {
        if (mine === asked.current) {
          setStatus(next);
        }
      },
      // The live connection says when something is wrong. Here the next question is the answer.
      () => {},
    );
  }, []);

  useEffect(() => {
    if (replayId === null) {
      return;
    }

    const ask = () => void follow(readReplay(replayId));
    ask();
    const timer = setInterval(ask, ASK_EVERY_MS);

    return () => clearInterval(timer);
  }, [replayId, follow]);

  const change = useCallback(
    (wanted: { paused?: boolean; speed?: number }) => {
      if (replayId !== null) {
        void follow(controlReplay(replayId, wanted));
      }
    },
    [replayId, follow],
  );

  return { status, change };
}
