import { createFileRoute } from '@tanstack/react-router';
import { COMPARE_ROUTE } from '@race-intelligence/shared/compare/CompareRoute.tsx';

/** One stored session, and the comparison of its laps. */
export const Route = createFileRoute('/sessions/$sessionId')({ ssr: false, ...COMPARE_ROUTE });
