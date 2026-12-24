import { useNavigate } from '@tanstack/react-router';
import { useState } from 'react';
import { replaysAreOn } from '../config/runtimeConfig';
import { roomIdOf, startReplay } from './client';

/** Plays a stored session on the live screens. */
export function ReplayButton({ sessionId }: { sessionId: string }) {
  const navigate = useNavigate();
  const [starting, setStarting] = useState(false);
  const [problem, setProblem] = useState<string | null>(null);
  if (!replaysAreOn()) {
    return null;
  }

  const start = () => {
    setStarting(true);
    setProblem(null);
    startReplay(sessionId).then(
      (replay) => void navigate({ to: '/rooms/$roomId', params: { roomId: roomIdOf(replay) } }),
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
