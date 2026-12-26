import { useCallback, useEffect, useRef, useState } from 'react';

/** After what the screen reader says itself about the focus, which would else talk over it. */
const AFTER_MS = 500;

/** What was done, for a `role="status"`. The same words twice are said twice. */
export function useSaid(): readonly [said: string, say: (words: string) => void] {
  const [said, setSaid] = useState('');
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined);
  useEffect(() => () => clearTimeout(timer.current), []);
  const say = useCallback((words: string) => {
    clearTimeout(timer.current);
    setSaid('');
    timer.current = setTimeout(() => setSaid(words), AFTER_MS);
  }, []);

  return [said, say];
}
