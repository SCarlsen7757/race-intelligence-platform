import { isPhone } from '@race-intelligence/shared/ui/textSize.ts';
import { TryAgain } from '@race-intelligence/shared/ui/TryAgain.tsx';
import { useEffect, useRef, useState, useSyncExternalStore } from 'react';
import { api, type Driver, type Sim } from './api';
import { DriverPanel } from './DriverPanel';
import { ErrorText, Field, Form, Submit } from './Form';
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

  // Back to the list from a driver, who is gone and had the focus.
  const list = useRef<HTMLUListElement>(null);
  const last = useRef('');
  useEffect(() => {
    if (selectedId === '' && document.activeElement === document.body) {
      list.current?.querySelector<HTMLElement>(`[href="#${CSS.escape(last.current)}"]`)?.focus();
    }
    last.current = selectedId;
  }, [selectedId]);

  /** How often a driver was chosen on a phone, where the panel is below the whole list. */
  const [chosen, setChosen] = useState(0);
  const toPanel = () => {
    if (isPhone()) {
      setChosen((times) => times + 1);
    }
  };

  if (roster === null) {
    return (
      <>
        <title>Drivers | Race Intelligence admin</title>
        <ErrorText>{loading.error}</ErrorText>
        {loading.error === null ? <p>Loading…</p> : <TryAgain retry={load} />}
      </>
    );
  }

  const selected = roster.drivers.find((driver) => driver.id === selectedId);

  return (
    <div className="drivers">
      <title>{`${selected?.displayName ?? 'Drivers'} | Race Intelligence admin`}</title>
      <section aria-labelledby="drivers-heading">
        <h2 id="drivers-heading">Drivers</h2>
        <ul ref={list} className="roster">
          {roster.drivers.map((driver) => (
            <li key={driver.id}>
              <a
                href={`#${driver.id}`}
                className="roster__driver"
                aria-current={driver === selected ? 'true' : undefined}
                onClick={toPanel}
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
              toPanel();
              window.location.hash = added.id;
            })
          }
        >
          <Field label="New driver" name="displayName" autoComplete="off">
            <Submit busy={adding.busy}>Add driver</Submit>
          </Field>
          <ErrorText>{adding.error}</ErrorText>
        </Form>
      </section>

      {selected === undefined ? (
        <p>
          {roster.drivers.length === 0
            ? 'Add the first driver. Then give them a key for their collector.'
            : 'Choose a driver to change what they may upload or to manage their keys.'}
        </p>
      ) : (
        // Its own instance per driver, so a new key on screen never follows to the next one.
        <DriverPanel
          key={selected.id}
          driver={selected}
          sims={roster.sims}
          onChanged={refresh}
          chosen={chosen}
        />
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
  return <span className="roster__state">Can upload {names}</span>;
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
