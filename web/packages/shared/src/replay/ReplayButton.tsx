import { useNavigate } from '@tanstack/react-router';
import { useEffect, useState } from 'react';
import { replaysAreOn } from '../config/runtimeConfig';
import { useRooms } from '../live/useLive';
import { roomIdOf, startReplay } from './client';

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
  const [roomId, setRoomId] = useState<string | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const appeared = rooms.some((room) => room.roomId === roomId);

  // The hub refuses to show a session that it does not know yet, so wait until it is live.
  useEffect(() => {
    if (roomId === null) {
      return;
    }

    if (appeared) {
      void navigate({ to: '/rooms/$roomId', params: { roomId }, search: { driver } } as never);
      return;
    }

    const timer = setTimeout(() => {
      setRoomId(null);
      setStarting(false);
      setProblem('The replay started, but did not reach the live service.');
    }, APPEARS_WITHIN_MS);

    return () => clearTimeout(timer);
  }, [roomId, appeared, driver, navigate]);

  if (!replaysAreOn()) {
    return null;
  }

  const start = () => {
    setStarting(true);
    setProblem(null);
    startReplay(sessionId).then(
      (replay) => setRoomId(roomIdOf(replay)),
      (error: unknown) => {
        setStarting(false);
        setProblem(error instanceof Error ? error.message : 'The replay did not start.');
      },
    );
  };

  return (
    <>
      <span role="status">{problem}</span>
      <button type="button" className="button" disabled={starting} onClick={start}>
        Replay
      </button>
    </>
  );
}
