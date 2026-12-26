import { MaybeButton } from '../ui/MaybeButton';
import { useNavigate } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { replaysAreOn } from '../config/runtimeConfig';
import { useRooms } from '../live/useLive';
import { roomIdOf, startReplay, type ReplayStatus } from './client';

/** The hub normally has it at once. */
const APPEARS_WITHIN_MS = 10_000;

interface ReplayButtonProps {
  sessionId: string;
  /** The number of the driver to begin with. */
  driver: number;
}

/** Plays a stored session on the live screens. */
export function ReplayButton({ sessionId, driver }: ReplayButtonProps) {
  const navigate = useNavigate();
  const rooms = useRooms();
  const [starting, setStarting] = useState(false);
  const [replay, setReplay] = useState<ReplayStatus | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const roomId = replay === null ? null : roomIdOf(replay);
  // When the session has become part of another one, the drivers have other numbers.
  const first = replay?.sessionId === sessionId ? driver : undefined;
  const appeared = rooms.some((room) => room.roomId === roomId);

  // The hub refuses to show a session that it does not know yet, so wait until it is live.
  useEffect(() => {
    if (roomId === null) {
      return;
    }

    if (appeared) {
      void navigate({
        to: '/rooms/$roomId',
        params: { roomId },
        search: { driver: first },
      } as never);
      return;
    }

    const timer = setTimeout(() => {
      setReplay(null);
      setStarting(false);
      setProblem('The replay started, but did not reach the live service.');
    }, APPEARS_WITHIN_MS);

    return () => clearTimeout(timer);
  }, [roomId, appeared, first, navigate]);

  if (!replaysAreOn()) {
    return null;
  }

  const start = () => {
    setStarting(true);
    setProblem(null);
    startReplay(sessionId).then(setReplay, (error: unknown) => {
      setStarting(false);
      setProblem(error instanceof Error ? error.message : 'The replay did not start.');
    });
  };

  return (
    <>
      <span role="status">{problem}</span>
      <MaybeButton className="button" isPossible={!starting} onClick={start}>
        Replay
      </MaybeButton>
    </>
  );
}
