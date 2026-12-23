import { createFileRoute } from '@tanstack/react-router';
import { SessionView } from '@race-intelligence/shared/tower/SessionView.tsx';

/** The old live page with the pit wall, until the new screens have everything it has. */
export const Route = createFileRoute('/rooms/$roomId_/wall')({
  ssr: false,
  component: SessionView,
});
