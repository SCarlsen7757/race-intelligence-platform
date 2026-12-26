import { createContext, useContext, useState } from 'react';
import { ApiError } from './api';

/** Called when the server says the login has ended. Null while nobody is signed in. */
export const SignedOutContext = createContext<(() => void) | null>(null);

/** Runs one request at a time, and keeps what went wrong until the next try. What is asked while it is busy is left. */
export function useAction() {
  const signedOut = useContext(SignedOutContext);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  async function perform(work: () => Promise<void>) {
    setBusy(true);
    setError(null);
    try {
      await work();
    } catch (failure) {
      if (!(failure instanceof ApiError)) {
        throw failure;
      }

      if (failure.status === 401 && signedOut !== null) {
        signedOut();
      } else {
        setError(failure.message);
      }
    } finally {
      setBusy(false);
    }
  }

  return {
    busy,
    error,
    run: (work: () => Promise<void>) => {
      if (!busy) {
        void perform(work);
      }
    },
  };
}
