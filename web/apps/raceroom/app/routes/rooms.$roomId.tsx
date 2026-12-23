import { createFileRoute } from '@tanstack/react-router';
import { SessionView } from '@race-intelligence/shared/tower/SessionView.tsx';

/** One session's timing tower, with the focus panel nested underneath it. */
export const Route = createFileRoute('/rooms/$roomId')({
  ssr: false,
  component: SessionView,
});
