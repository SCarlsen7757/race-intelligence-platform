import { createFileRoute } from '@tanstack/react-router';
import { RACE_ROUTE } from '@race-intelligence/shared/race/RaceView.tsx';
import { CLIENT_ONLY } from '../clientOnly';

/** One live session. */
export const Route = createFileRoute('/rooms/$roomId')({ ...CLIENT_ONLY, ...RACE_ROUTE });
