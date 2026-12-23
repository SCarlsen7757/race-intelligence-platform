import { createFileRoute } from '@tanstack/react-router';
import { RaceView } from '@race-intelligence/shared/race/RaceView.tsx';

/** One live session. */
export const Route = createFileRoute('/rooms/$roomId')({ ssr: false, component: RaceView });
