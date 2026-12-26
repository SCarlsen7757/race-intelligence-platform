import { CopyButton } from '@race-intelligence/shared/ui/CopyButton.tsx';
import { download } from '@race-intelligence/shared/ui/download.ts';
import { MaybeButton } from '@race-intelligence/shared/ui/MaybeButton.tsx';
import { useState } from 'react';
import type { IssuedKey, Sim } from './api';
import { simName } from './Drivers';
import { Field } from './Form';
import { addressFor, serverOf, settingsText } from './settingsText';

/** The files that a collector needs, one for each simulator that the driver may upload from. */
export function SettingsFiles({
  issued,
  uploadSims,
  sims,
}: {
  issued: IssuedKey;
  uploadSims: readonly string[];
  sims: readonly Sim[];
}) {
  const [address, setAddress] = useState(() => addressFor(location));
  const server = serverOf(address);

  if (uploadSims.length === 0) {
    return <p>Choose a simulator under May upload to get the settings file for the collector.</p>;
  }

  return (
    <>
      <Field
        label="Server address"
        hint="Where the collector finds this server"
        type="url"
        pattern="https?://.+"
        autoComplete="off"
        value={address}
        onInput={({ currentTarget }) => setAddress(currentTarget.value)}
      />
      {uploadSims.map((sim) => (
        <SettingsFile
          key={sim}
          sim={sim}
          name={simName(sim, sims)}
          server={server}
          issued={issued}
        />
      ))}
      <p>Put the file in the folder of the collector. The key is in it.</p>
    </>
  );
}

function SettingsFile({
  sim,
  name,
  server,
  issued,
}: {
  sim: string;
  name: string;
  server: string | null;
  issued: IssuedKey;
}) {
  // The same in the file and in the copied text, and another one for each simulator.
  const [clientId] = useState(() => crypto.randomUUID());
  const text = server === null ? '' : settingsText({ server, sim, clientId, issued });
  const file = `appsettings.${sim}.json`;

  return (
    <div className="settings-file" role="group" aria-label={`Settings file for ${name}`}>
      <MaybeButton
        className="button button--primary"
        isPossible={server !== null}
        onClick={() => download(file, 'application/json', text)}
      >
        Download {file}
      </MaybeButton>
      <CopyButton key={text} label="Copy its text" text={text} isPossible={server !== null} />
    </div>
  );
}
