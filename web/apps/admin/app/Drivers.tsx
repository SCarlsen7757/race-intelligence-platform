import { useEffect, useState, useSyncExternalStore } from 'react';
import { api, type Driver, type Sim } from './api';
import { DriverPanel } from './DriverPanel';
import { ErrorText, Field, Form } from './Form';
import { useAction } from './useAction';

interface Roster {
  readonly drivers: readonly Driver[];
  readonly sims: readonly Sim[];
}

export function Drivers() {
  const [roster, setRoster] = useState<Roster | null>(null);
  const loading = useAction();
  const adding = useAction();
  const selectedId = useSelectedId();

  async function refresh() {
    const [drivers, sims] = await Promise.all([api.drivers(), api.sims()]);
    setRoster({ drivers, sims });
  }

  const load = () => loading.run(refresh);

  // Once, when the list opens.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, []);

  if (roster === null) {
    return loading.error === null ? (
      <p>Loading…</p>
    ) : (
      <>
        <ErrorText>{loading.error}</ErrorText>
        <button type="button" className="button" onClick={load}>
          Try again
        </button>
      </>
    );
  }

  const selected = roster.drivers.find((driver) => driver.id === selectedId);

  return (
    <div className="drivers">
      <section aria-labelledby="drivers-heading">
        <h2 id="drivers-heading">Drivers</h2>
        <ul className="roster">
          {roster.drivers.map((driver) => (
            <li key={driver.id}>
              <a
                href={`#${driver.id}`}
                className="roster__driver"
                aria-current={driver === selected ? 'true' : undefined}
              >
                <span>{driver.displayName}</span>
                <UploadState driver={driver} sims={roster.sims} />
              </a>
            </li>
          ))}
        </ul>
        <Form
          className="inline-form"
          onSubmit={(field, form) =>
            adding.run(async () => {
              const added = await api.addDriver(field('displayName'));
              form.reset();
              await refresh();
              window.location.hash = added.id;
            })
          }
        >
          <Field label="New driver" name="displayName" autoComplete="off" />
          <button type="submit" className="button" disabled={adding.busy}>
            Add driver
          </button>
          <ErrorText>{adding.error}</ErrorText>
        </Form>
      </section>

      {selected === undefined ? (
        <p className="empty">
          {roster.drivers.length === 0
            ? 'Add the first driver. Then give them a key for their collector.'
            : 'Choose a driver to change what they may upload or to manage their keys.'}
        </p>
      ) : (
        // Its own instance per driver, so a new key on screen never follows to the next one.
        <DriverPanel key={selected.id} driver={selected} sims={roster.sims} onChanged={refresh} />
      )}
    </div>
  );
}

/** Whether this driver can upload, or the one thing that is missing. */
function UploadState({ driver, sims }: { driver: Driver; sims: readonly Sim[] }) {
  if (driver.uploadSims.length === 0) {
    return <span className="roster__state">Uploads are off</span>;
  }

  if (driver.keys.every((key) => key.revokedAt !== null)) {
    return <span className="roster__state roster__state--missing">Needs a key</span>;
  }

  const names = driver.uploadSims.map((key) => simName(key, sims)).join(', ');
  return <span className="roster__state roster__state--ready">Can upload {names}</span>;
}

export function simName(key: string, sims: readonly Sim[]): string {
  return sims.find((sim) => sim.key === key)?.name ?? key;
}

/** The driver named in the address, so a reload and the back button keep the place. */
function useSelectedId(): string {
  return useSyncExternalStore(
    (changed) => {
      window.addEventListener('hashchange', changed);
      return () => window.removeEventListener('hashchange', changed);
    },
    () => window.location.hash.slice(1),
  );
}
