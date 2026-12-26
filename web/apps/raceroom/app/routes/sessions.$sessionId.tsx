import { createFileRoute } from '@tanstack/react-router';
import { SESSION_ROUTE } from '@race-intelligence/shared/stored/SessionRoute.tsx';
import { CLIENT_ONLY } from '../clientOnly';

/** One stored session, its laps and how it went. */
export const Route = createFileRoute('/sessions/$sessionId')({ ...CLIENT_ONLY, ...SESSION_ROUTE });
