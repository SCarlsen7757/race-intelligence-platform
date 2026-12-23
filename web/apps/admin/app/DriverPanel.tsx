import { useId, useState, type ReactNode } from 'react';
import { api, type CollectorKey, type Driver, type IssuedKey, type Sim } from './api';
import { simName } from './Drivers';
import { ErrorText, Field, Form } from './Form';
import { useAction } from './useAction';

interface Props {
  readonly driver: Driver;
  readonly sims: readonly Sim[];
  readonly onChanged: () => Promise<void>;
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

function DriverName({ driver, onChanged }: Props) {
  const [editing, setEditing] = useState(false);
  const { busy, error, run } = useAction();

  if (!editing) {
    return (
      <div className="driver__name">
        <h2>{driver.displayName}</h2>
        <button type="button" className="link-button" onClick={() => setEditing(true)}>
          Rename
        </button>
      </div>
    );
  }

  return (
    <Form
      className="inline-form"
      onSubmit={(field) =>
        run(async () => {
          await api.rename(driver.id, field('displayName'));
          await onChanged();
          setEditing(false);
        })
      }
    >
      <Field
        label="Name"
        name="displayName"
        defaultValue={driver.displayName}
        autoComplete="off"
        autoFocus
      />
      <button type="submit" className="button" disabled={busy}>
        Save name
      </button>
      <button type="button" className="link-button" onClick={() => setEditing(false)}>
        Cancel
      </button>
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
      {keys.map((key) => (
        <label key={key} className="choice">
          <input
            type="checkbox"
            checked={driver.uploadSims.includes(key)}
            disabled={busy}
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
      {issued !== null && <NewKey issued={issued} onDone={() => setIssued(null)} />}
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
        <Field label="Computer" name="label" autoComplete="off" />
        <button type="submit" className="button" disabled={busy}>
          Create key
        </button>
        <ErrorText>{error}</ErrorText>
      </Form>
    </Section>
  );
}

function NewKey({ issued, onDone }: { issued: IssuedKey; onDone: () => void }) {
  const [copied, setCopied] = useState(false);
  const id = useId();

  return (
    <div className="new-key" role="status">
      <label htmlFor={id}>Key for {issued.key.label}</label>
      <div className="new-key__value">
        <input id={id} readOnly value={issued.secret} onFocus={(event) => event.target.select()} />
        <button
          type="button"
          className="button button--primary"
          onClick={() =>
            void navigator.clipboard.writeText(issued.secret).then(() => setCopied(true))
          }
        >
          {copied ? 'Copied' : 'Copy key'}
        </button>
      </div>
      <p>
        Copy it now, because it cannot be shown again. The collector needs it in two settings:{' '}
        <code>Collector__Ingest__ApiKey</code> and <code>Collector__Live__ApiKey</code>.
      </p>
      <button type="button" className="link-button" onClick={onDone}>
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
  const [asking, setAsking] = useState(false);
  const { busy, error, run } = useAction();

  if (key.revokedAt !== null) {
    return (
      <li className="rows__row rows__row--ended">
        <span>{key.label}</span>
        <span>Revoked {date(key.revokedAt)}</span>
      </li>
    );
  }

  return (
    <li className="rows__row">
      <span>{key.label}</span>
      <span className="rows__detail">Created {date(key.createdAt)}</span>
      {asking ? (
        <div className="rows__confirm">
          <span>The collector on {key.label} stops within a minute. This cannot be undone.</span>
          <button
            type="button"
            className="button button--danger"
            disabled={busy}
            onClick={() =>
              run(async () => {
                await api.revokeKey(driverId, key.id);
                await onRevoked();
              })
            }
          >
            Revoke key
          </button>
          <button type="button" className="link-button" autoFocus onClick={() => setAsking(false)}>
            Keep key
          </button>
        </div>
      ) : (
        <button
          type="button"
          className="link-button"
          aria-label={`Revoke ${key.label}`}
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
              <button
                type="button"
                className="link-button"
                aria-label={`Unlink ${account.simDriverId}`}
                disabled={busy}
                onClick={() =>
                  run(async () => {
                    await api.unlinkAccount(driver.id, account);
                    await onChanged();
                  })
                }
              >
                Unlink
              </button>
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
          <Field label="Driver id" name="simDriverId" autoComplete="off" spellCheck={false} />
          <button type="submit" className="button" disabled={busy}>
            Link account
          </button>
        </Form>
      )}
      <ErrorText>{error}</ErrorText>
    </Section>
  );
}

function Section({ title, children }: { title: string; children: ReactNode }) {
  const id = useId();

  return (
    <section className="driver__section" aria-labelledby={id}>
      <h3 id={id}>{title}</h3>
      {children}
    </section>
  );
}

const date = (value: string) =>
  new Date(value).toLocaleDateString(undefined, { dateStyle: 'medium' });
