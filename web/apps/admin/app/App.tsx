import { useEffect, useState } from 'react';
import { ThemeButton } from '@race-intelligence/shared/ui/ThemeButton.tsx';
import { api, type Account } from './api';
import { Drivers } from './Drivers';
import { ErrorText } from './Form';
import { SetUp, SignIn } from './SignIn';
import { SignedOutContext, useAction } from './useAction';

const NOBODY: Account = { userName: null, needsSetup: false };

export function App() {
  const [account, setAccount] = useState<Account | null>(null);
  const loading = useAction();
  const signingOut = useAction();
  const load = () => loading.run(async () => setAccount(await api.account()));

  // Once, when the page opens.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(load, []);

  if (account === null) {
    return (
      <main className="gate">
        {loading.error === null ? (
          <p>Loading…</p>
        ) : (
          <>
            <ErrorText>{loading.error}</ErrorText>
            <button type="button" className="button" onClick={load}>
              Try again
            </button>
          </>
        )}
      </main>
    );
  }

  if (account.userName === null) {
    return account.needsSetup ? <SetUp onDone={setAccount} /> : <SignIn onDone={setAccount} />;
  }

  return (
    <SignedOutContext value={() => setAccount(NOBODY)}>
      <div className="page">
        <header className="page__header">
          <h1 className="page__title">Race Intelligence admin</h1>
          <div className="page__end">
            <span className="page__details">{account.userName}</span>
            <ThemeButton />
            <button
              type="button"
              className="button"
              disabled={signingOut.busy}
              onClick={() =>
                signingOut.run(async () => {
                  await api.signOut();
                  setAccount(NOBODY);
                })
              }
            >
              Sign out
            </button>
          </div>
        </header>
        <main className="page__main">
          <ErrorText>{signingOut.error}</ErrorText>
          <Drivers />
        </main>
      </div>
    </SignedOutContext>
  );
}
