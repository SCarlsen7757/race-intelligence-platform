import type { ReactNode } from 'react';
import { api, type Account } from './api';
import { ErrorText, Field, Form } from './Form';
import { useAction } from './useAction';

interface Props {
  readonly onDone: (account: Account) => void;
}

export function SignIn({ onDone }: Props) {
  const { busy, error, run } = useAction();

  return (
    <Gate title="Sign in">
      <Form
        onSubmit={(field) =>
          run(async () => onDone(await api.signIn(field('userName'), field('password'))))
        }
      >
        <NameField />
        <Field label="Password" name="password" type="password" autoComplete="current-password" />
        <ErrorText>{error}</ErrorText>
        <button type="submit" className="button button--primary" disabled={busy}>
          Sign in
        </button>
      </Form>
    </Gate>
  );
}

export function SetUp({ onDone }: Props) {
  const { busy, error, run } = useAction();

  return (
    <Gate title="Create the first admin">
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
          spellCheck={false}
        />
        <NameField />
        <Field
          label="Password"
          name="password"
          type="password"
          autoComplete="new-password"
          minLength={12}
          hint="At least 12 characters. A few words in a row work well."
        />
        <ErrorText>{error}</ErrorText>
        <button type="submit" className="button button--primary" disabled={busy}>
          Create admin
        </button>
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
      spellCheck={false}
    />
  );
}

function Gate({ title, children }: { title: string; children: ReactNode }) {
  return (
    <main className="gate">
      <title>{`${title} | Race Intelligence admin`}</title>
      <p className="gate__product">Race Intelligence admin</p>
      <h1>{title}</h1>
      {children}
    </main>
  );
}
