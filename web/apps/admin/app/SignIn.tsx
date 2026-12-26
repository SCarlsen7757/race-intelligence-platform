import type { ReactNode } from 'react';
import { api, type Account } from './api';
import { ErrorText, Field, Form, PasswordField, Submit } from './Form';
import { useAction } from './useAction';
import { useArrival } from './useArrival';

interface Props {
  readonly onDone: (account: Account) => void;
  /** Whether somebody came here from another page, which had the focus. */
  readonly isNext: boolean;
}

export function SignIn({ onDone, isNext }: Props) {
  const { busy, error, run } = useAction();

  return (
    <Gate title="Sign in" isNext={isNext}>
      <Form
        onSubmit={(field) =>
          run(async () => onDone(await api.signIn(field('userName'), field('password'))))
        }
      >
        <NameField />
        <PasswordField autoComplete="current-password" />
        <ErrorText>{error}</ErrorText>
        <Submit busy={busy} className="button button--primary">
          Sign in
        </Submit>
      </Form>
      <details>
        <summary>I forgot the password</summary>
        <p>Whoever runs the server can make a new one there:</p>
        <code>
          docker compose exec identity dotnet RaceIntelligence.Identity.Api.dll reset-password{' '}
          &lt;name&gt;
        </code>
      </details>
    </Gate>
  );
}

/** The browser keeps the login only over HTTPS. Without it, nobody should send a password only to learn that. */
export const NotSecure = () => (
  <Gate title="Signing in needs HTTPS" isNext={false}>
    <p>
      Open this page at an address that begins with https, or at localhost on the server itself. The
      deployment guide says how to reach it from another computer.
    </p>
  </Gate>
);

export function SetUp({ onDone, isNext }: Props) {
  const { busy, error, run } = useAction();

  return (
    <Gate title="Create the first admin" isNext={isNext}>
      <p>
        The setup code is in the log of the identity service. It shows that you are the one running
        this server.
      </p>
      <Form
        onSubmit={(field) =>
          run(async () =>
            onDone(await api.setUp(field('code'), field('userName'), field('password'))),
          )
        }
      >
        <Field
          label="Setup code"
          name="code"
          autoComplete="off"
          autoCapitalize="characters"
          autoCorrect="off"
          spellCheck={false}
        />
        <NameField />
        <PasswordField
          autoComplete="new-password"
          minLength={12}
          hint="At least 12 characters. A few words in a row work well."
        />
        <ErrorText>{error}</ErrorText>
        <Submit busy={busy} className="button button--primary">
          Create admin
        </Submit>
      </Form>
    </Gate>
  );
}

function NameField() {
  return (
    <Field
      label="Name"
      name="userName"
      autoComplete="username"
      autoCapitalize="none"
      autoCorrect="off"
      spellCheck={false}
    />
  );
}

function Gate({
  title,
  isNext,
  children,
}: {
  title: string;
  isNext: boolean;
  children: ReactNode;
}) {
  return (
    <main className="gate">
      <title>{`${title} | Race Intelligence admin`}</title>
      <p className="gate__product">Race Intelligence admin</p>
      <h1 ref={useArrival(isNext)} tabIndex={-1}>
        {title}
      </h1>
      {children}
    </main>
  );
}
