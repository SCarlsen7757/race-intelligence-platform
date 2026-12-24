import { createFileRoute } from '@tanstack/react-router';
import { RACE_ROUTE } from '@race-intelligence/shared/race/RaceView.tsx';

/** One live session. */
export const Route = createFileRoute('/rooms/$roomId')({ ssr: false, ...RACE_ROUTE });
