import { isStillAt, passFocusOn } from '@race-intelligence/shared/ui/buttons.ts';
import { CopyButton } from '@race-intelligence/shared/ui/CopyButton.tsx';
import { MaybeButton } from '@race-intelligence/shared/ui/MaybeButton.tsx';
import { useId, useRef, useState, type ReactNode } from 'react';
import { api, type CollectorKey, type Driver, type IssuedKey, type Sim } from './api';
import { simName } from './Drivers';
import { ErrorText, Field, Form, Submit } from './Form';
import { useAction } from './useAction';
import { useArrival } from './useArrival';

interface Props {
  readonly driver: Driver;
  readonly sims: readonly Sim[];
  readonly onChanged: () => Promise<void>;
  /** How often somebody went from the list to a driver. */
  readonly chosen: number;
}

export function DriverPanel(props: Props) {
  return (
    <article className="driver">
      <DriverName {...props} />
      <Uploads {...props} />
      <Keys {...props} />
      <Accounts {...props} />
    </article>
  );
}

function DriverName({ driver, onChanged, chosen }: Props) {
  /** Null when it has not just been closed. After that the keyboard goes back to the button. */
  const [editing, setEditing] = useState<boolean | null>(null);
  const { busy, error, run } = useAction();
  const heading = useArrival(chosen);

  if (editing !== true) {
    return (
      <div className="driver__name">
        <h2 ref={heading} tabIndex={-1}>
          {driver.displayName}
        </h2>
        <button
          type="button"
          className="link-button"
          autoFocus={editing === false}
          onClick={() => setEditing(true)}
        >
          Rename
        </button>
      </div>
    );
  }

  return (
    <Form
      className="inline-form"
      onSubmit={(field, form) =>
        run(async () => {
          await api.rename(driver.id, field('displayName'));
          await onChanged();
          setEditing(isStillAt(form) ? false : null);
        })
      }
    >
      <Field
        label="Name"
        name="displayName"
        defaultValue={driver.displayName}
        autoComplete="off"
        autoFocus
      >
        <Submit busy={busy}>Save name</Submit>
        <button type="button" className="link-button" onClick={() => setEditing(false)}>
          Cancel
        </button>
      </Field>
      <ErrorText>{error}</ErrorText>
    </Form>
  );
}

function Uploads({ driver, sims, onChanged }: Props) {
  const { busy, error, run } = useAction();

  // A simulator that is no longer configured stays here for as long as someone may upload it.
  const keys = [...new Set([...sims.map((sim) => sim.key), ...driver.uploadSims])];

  return (
    <Section title="May upload">
      {keys.length === 0 && (
        <p>
          No simulators are set up on this server. Add one with the setting{' '}
          <code>Identity__Sims__raceroom=RaceRoom</code>.
        </p>
      )}
      <div role="group" aria-label="May upload">
        {keys.map((key) => (
          <label key={key} className="choice">
            <input
              type="checkbox"
              checked={driver.uploadSims.includes(key)}
              aria-disabled={busy}
              onChange={(event) => {
                const allowed = event.currentTarget.checked;
                run(async () => {
                  await api.setUpload(driver.id, key, allowed);
                  await onChanged();
                });
              }}
            />
            {simName(key, sims)}
          </label>
        ))}
      </div>
      <ErrorText>{error}</ErrorText>
    </Section>
  );
}

function Keys({ driver, onChanged }: Props) {
  const [issued, setIssued] = useState<IssuedKey | null>(null);
  const { busy, error, run } = useAction();

  return (
    <Section title="Collector keys">
      <p>One key for each computer, so you can stop one without stopping the others.</p>
      {driver.keys.length > 0 && (
        <ul className="rows">
          {driver.keys.map((key) => (
            <KeyRow
              key={key.id}
              driverId={driver.id}
              collectorKey={key}
              onRevoked={async () => {
                await onChanged();
                setIssued((shown) => (shown?.key.id === key.id ? null : shown));
              }}
            />
          ))}
        </ul>
      )}
      {issued !== null && (
        <NewKey key={issued.key.id} issued={issued} onDone={() => setIssued(null)} />
      )}
      <Form
        className="inline-form"
        onSubmit={(field, form) =>
          run(async () => {
            setIssued(await api.createKey(driver.id, field('label')));
            form.reset();
            await onChanged();
          })
        }
      >
        <Field label="Computer" name="label" autoComplete="off">
          <Submit busy={busy}>Create key</Submit>
        </Field>
        <ErrorText>{error}</ErrorText>
      </Form>
    </Section>
  );
}

function NewKey({ issued, onDone }: { issued: IssuedKey; onDone: () => void }) {
  const id = useId();
  const field = useRef<HTMLInputElement>(null);

  return (
    // The keyboard goes to the button for copying it, and that says what it is in.
    <div className="new-key" role="group" aria-labelledby={`${id}-label`}>
      <label id={`${id}-label`} htmlFor={id}>
        Key for {issued.key.label}
      </label>
      <input
        ref={field}
        id={id}
        readOnly
        value={issued.secret}
        onFocus={(event) => event.target.select()}
      />
      <CopyButton label="Copy key" text={issued.secret} field={field} autoFocus />
      <p>
        Copy it now, because it cannot be shown again. The collector needs it in two settings:{' '}
        <code>Collector__Ingest__ApiKey</code> and <code>Collector__Live__ApiKey</code>.
      </p>
      <button
        type="button"
        className="link-button"
        onClick={({ currentTarget }) => {
          passFocusOn(currentTarget);
          onDone();
        }}
      >
        Hide key
      </button>
    </div>
  );
}

function KeyRow({
  driverId,
  collectorKey: key,
  onRevoked,
}: {
  driverId: string;
  collectorKey: CollectorKey;
  onRevoked: () => Promise<void>;
}) {
  /** Null until it has been asked. After that the keyboard goes back to the button. */
  const [asking, setAsking] = useState<boolean | null>(null);
  const { busy, error, run } = useAction();
  const row = useRef<HTMLLIElement>(null);

  if (key.revokedAt !== null) {
    return (
      <li ref={row} className="rows__row rows__row--ended" tabIndex={-1}>
        <span>{key.label}</span>
        <span>Revoked {date(key.revokedAt)}</span>
      </li>
    );
  }

  return (
    <li ref={row} className="rows__row" tabIndex={-1}>
      <span>{key.label}</span>
      <span className="rows__detail">Created {date(key.createdAt)}</span>
      {asking ? (
        <div className="rows__confirm">
          <span>The collector on {key.label} stops within a minute. This cannot be undone.</span>
          <MaybeButton
            className="button button--danger"
            isPossible={!busy}
            onClick={() =>
              run(async () => {
                await api.revokeKey(driverId, key.id);
                // The buttons go, and the row says from now on that it is revoked. It is not there when
                // another driver has been chosen in the meantime.
                if (row.current !== null && isStillAt(row.current)) {
                  row.current.focus();
                }
                await onRevoked();
              })
            }
          >
            Revoke key
          </MaybeButton>
          <button type="button" className="link-button" autoFocus onClick={() => setAsking(false)}>
            Keep key
          </button>
        </div>
      ) : (
        <button
          type="button"
          className="link-button"
          aria-label={`Revoke ${key.label}`}
          autoFocus={asking === false}
          onClick={() => setAsking(true)}
        >
          Revoke
        </button>
      )}
      <ErrorText>{error}</ErrorText>
    </li>
  );
}

function Accounts({ driver, sims, onChanged }: Props) {
  const simId = useId();
  const { busy, error, run } = useAction();

  return (
    <Section title="Simulator accounts">
      <p>
        The ids that simulators know this driver by. A session driven with another account is still
        stored, but it is marked.
      </p>
      {driver.aliases.length > 0 && (
        <ul className="rows">
          {driver.aliases.map((account) => (
            <li key={`${account.simKey}/${account.simDriverId}`} className="rows__row">
              <span>{account.simDriverId}</span>
              <span className="rows__detail">{simName(account.simKey, sims)}</span>
              <MaybeButton
                className="link-button"
                aria-label={`Unlink ${account.simDriverId}`}
                isPossible={!busy}
                onClick={({ currentTarget }) =>
                  run(async () => {
                    await api.unlinkAccount(driver.id, account);
                    if (isStillAt(currentTarget)) {
                      passFocusOn(currentTarget);
                    }
                    await onChanged();
                  })
                }
              >
                Unlink
              </MaybeButton>
            </li>
          ))}
        </ul>
      )}
      {sims.length > 0 && (
        <Form
          className="inline-form"
          onSubmit={(field, form) =>
            run(async () => {
              await api.linkAccount(driver.id, field('simKey'), field('simDriverId'));
              form.reset();
              await onChanged();
            })
          }
        >
          <div className="field">
            <label htmlFor={simId}>Simulator</label>
            <select id={simId} name="simKey">
              {sims.map((sim) => (
                <option key={sim.key} value={sim.key}>
                  {sim.name}
                </option>
              ))}
            </select>
          </div>
          <Field
            label="Driver id"
            name="simDriverId"
            autoComplete="off"
            autoCapitalize="none"
            autoCorrect="off"
            spellCheck={false}
          >
            <Submit busy={busy}>Link account</Submit>
          </Field>
        </Form>
      )}
      <ErrorText>{error}</ErrorText>
    </Section>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  const id = useId();

  return (
    // It takes the focus when what had it in there is gone.
    <section className="driver__section" aria-labelledby={id} tabIndex={-1}>
      <h3 id={id}>{title}</h3>
      {children}
    </section>
  );
}

const date = (value: string) =>
  new Date(value).toLocaleDateString(undefined, { dateStyle: 'medium' });
