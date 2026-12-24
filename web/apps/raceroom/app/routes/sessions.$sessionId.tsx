import { createFileRoute } from '@tanstack/react-router';
import { SESSION_ROUTE } from '@race-intelligence/shared/stored/SessionRoute.tsx';

/** One stored session, its laps and how it went. */
export const Route = createFileRoute('/sessions/$sessionId')({ ssr: false, ...SESSION_ROUTE });
