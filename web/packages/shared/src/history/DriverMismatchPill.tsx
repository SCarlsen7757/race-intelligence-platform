import type { StoredSession } from './contracts';

/** Tells that a session was driven with another account than its uploader's. */
export function DriverMismatchPill({ session }: { session: StoredSession }) {
  return session.driverMismatch ? (
    <span
      className="pill pill--warn"
      title="Driven with a simulator account that is not linked to the driver who uploaded it"
    >
      Other account
    </span>
  ) : null;
}
