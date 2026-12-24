import { useCallback, useEffect, useRef, useState } from 'react';
import { controlReplay, readReplay, type ReplayStatus } from './client';

/** Often enough to see soon that somebody else has paused it. */
const ASK_EVERY_MS = 2000;

const isOver = ({ state }: ReplayStatus) => state === 'Ended' || state === 'Failed';

/**
 * The state of the replay that a live session shows, and a way to change it. Null shows none, and keeps
 * what was last known.
 *
 * Asking also tells the service that somebody is watching. Without that it stops.
 */
export function useReplay(replayId: string | null) {
  const [status, setStatus] = useState<ReplayStatus | null>(null);
  // An answer that was asked for before a change does not know about it.
  const changes = useRef(0);

  useEffect(() => {
    if (replayId === null) {
      return;
    }

    let timer: ReturnType<typeof setTimeout> | undefined;
    let stopped = false;
    const ask = async () => {
      const asked = changes.current;
      try {
        const answer = await readReplay(replayId);
        if (stopped) {
          return;
        }
        // Once it is over nothing changes any more, so that is always the newest answer.
        if (asked === changes.current || isOver(answer)) {
          setStatus(answer);
        }
        if (isOver(answer)) {
          return;
        }
      } catch {
        // The live connection says when something is wrong. Here the next question is the answer.
      }

      if (!stopped) {
        timer = setTimeout(() => void ask(), ASK_EVERY_MS);
      }
    };

    void ask();

    return () => {
      stopped = true;
      clearTimeout(timer);
    };
  }, [replayId]);

  const change = useCallback(
    (wanted: { paused?: boolean; speed?: number }) => {
      if (replayId === null) {
        return;
      }

      const mine = ++changes.current;
      controlReplay(replayId, wanted).then(
        (answer) => {
          if (mine === changes.current) {
            setStatus((last) =>
              last?.replayId === answer.replayId && isOver(last) ? last : answer,
            );
          }
        },
        () => {},
      );
    },
    [replayId],
  );

  return { status, change };
}
