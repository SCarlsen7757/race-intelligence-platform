import { MaybeButton } from '@race-intelligence/shared/ui/MaybeButton.tsx';
import { SkipButton } from '@race-intelligence/shared/ui/SkipButton.tsx';
import { TryAgain } from '@race-intelligence/shared/ui/TryAgain.tsx';
import { useEffect, useRef, useState } from 'react';
import { api, type Account } from './api';
import { Drivers } from './Drivers';
import { ErrorText } from './Form';
import { NotSecure, SetUp, SignIn } from './SignIn';
import { SignedOutContext, useAction } from './useAction';
import { useArrival } from './useArrival';

const NOBODY: Account = { userName: null, needsSetup: false };

export function App() {
  const [account, setAccount] = useState<Account | null>(null);
  /** Whether this is the second page, after signing in or out. */
  const [isNext, setIsNext] = useState(false);
  const go = (next: Account) => {
    setIsNext(true);
    setAccount(next);
  };
  const loading = useAction();
  const signingOut = useAction();
  const main = useRef<HTMLElement>(null);
  const load = (show: (account: Account) => void) =>
    loading.run(async () => show(await api.account()));

  // Once, when the page opens.
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => load(setAccount), []);

  if (account === null) {
    return (
      <main className="gate" tabIndex={-1}>
        <title>Race Intelligence admin</title>
        <ErrorText>{loading.error}</ErrorText>
        {loading.error === null ? <p>Loading…</p> : <TryAgain retry={() => load(go)} />}
      </main>
    );
  }

  if (account.userName === null) {
    if (!window.isSecureContext) {
      return <NotSecure />;
    }

    const Gate = account.needsSetup ? SetUp : SignIn;
    return <Gate onDone={go} isNext={isNext} />;
  }

  return (
    <SignedOutContext value={() => go(NOBODY)}>
      <div className="page">
        <SkipButton to={main} />
        <header className="page__header">
          <Title isNext={isNext} />
          <div className="page__end">
            <span className="page__details">{account.userName}</span>
            <MaybeButton
              className="button"
              isPossible={!signingOut.busy}
              onClick={() =>
                signingOut.run(async () => {
                  await api.signOut();
                  go(NOBODY);
                })
              }
            >
              Sign out
            </MaybeButton>
          </div>
        </header>
        <main ref={main} className="page__main" tabIndex={-1}>
          <ErrorText>{signingOut.error}</ErrorText>
          <Drivers />
        </main>
      </div>
    </SignedOutContext>
  );
}

const Title = ({ isNext }: { isNext: boolean }) => (
  <h1 ref={useArrival(isNext)} className="page__title" tabIndex={-1}>
    Race Intelligence admin
  </h1>
);
