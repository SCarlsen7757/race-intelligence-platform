import { useLastError, useLive } from '../live/useLive';

/**
 * Shows the hub's answer when a viewer asks for something it cannot have.
 *
 * Without it, a driver with no collector looks the same as one whose telemetry has not arrived yet.
 */
export function ErrorBanner() {
  const { store } = useLive();
  const error = useLastError();

  if (error === null) {
    return null;
  }

  return (
    <div className="page__notice" role="status">
      <span>{error.message}</span>
      <button type="button" className="button" onClick={() => store.clearError()}>
        Dismiss
      </button>
    </div>
  );
}
