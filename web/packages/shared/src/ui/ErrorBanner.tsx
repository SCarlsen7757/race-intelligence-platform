import { useLastError, useLive } from '../live/useLive';

/**
 * Shows the hub's answer when a viewer asks for something it cannot have.
 *
 * Without it, a driver with no collector looks the same as one whose telemetry has not arrived yet.
 */
export function ErrorBanner({ onDismiss }: { onDismiss: () => void }) {
  const { store } = useLive();
  const error = useLastError();

  return (
    <div role="status">
      {error !== null && (
        <div className="page__notice">
          <span>{error.message}</span>
          <button
            type="button"
            className="button"
            onClick={() => {
              store.clearError();
              onDismiss();
            }}
          >
            Dismiss
          </button>
        </div>
      )}
    </div>
  );
}
