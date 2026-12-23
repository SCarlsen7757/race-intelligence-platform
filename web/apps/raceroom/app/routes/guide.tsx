import { createFileRoute } from '@tanstack/react-router';
import { GuideView } from '@race-intelligence/shared/guide/GuideView.tsx';

/** What everything on the other screens means. */
export const Route = createFileRoute('/guide')({ component: GuideView });
