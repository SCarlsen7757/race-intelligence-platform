import { createFileRoute } from '@tanstack/react-router';
import { SessionsView } from '@race-intelligence/shared/sessions/SessionsView.tsx';
import { CLIENT_ONLY } from '../clientOnly';

/** Every session, live and stored. Client only: what is live has changed before a server could send it. */
export const Route = createFileRoute('/')({
  ...CLIENT_ONLY,
  component: SessionsView,
});
