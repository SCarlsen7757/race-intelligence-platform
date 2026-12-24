import { useEffect, useRef, type ReactNode } from 'react';
import { Warnings } from './KeyFigures';
import { useRaceSession } from './session';

/** One figure as large as its pane, to be read from across the room. */
export function Board({ children }: { children: ReactNode }) {
  return <dl className="board">{children}</dl>;
}

/** Smaller steps than this cannot be seen. */
const STEP = 0.1;
const SMALLEST = 0.3;

/** Makes the text in an element smaller for as long as there is not room for all of it. */
function useFit<T extends HTMLElement>() {
  const element = useRef<T>(null);

  useEffect(() => {
    const box = element.current!;
    const fit = () => {
      let size = 1;
      do {
        box.style.setProperty('--fit', String(size));
        size -= STEP;
      } while (size > SMALLEST && box.scrollHeight > box.clientHeight);
    };

    const resized = new ResizeObserver(fit);
    resized.observe(box);
    const changed = new MutationObserver(fit);
    changed.observe(box, { childList: true, characterData: true, subtree: true });
    void document.fonts?.ready.then(fit);

    return () => {
      resized.disconnect();
      changed.disconnect();
    };
  }, []);

  return element;
}

/** Yellow sectors and everything else out of the ordinary. Empty when all is well. */
export function BoardWarnings() {
  const { race, stale } = useRaceSession();
  const list = useFit<HTMLUListElement>();
  // Without news, a sector that was green can be yellow again.
  const flags = stale ? race.flags.filter(({ flag }) => flag === 'yellow') : race.flags;

  return (
    <section className="board board--warnings" aria-label="Flags and warnings">
      <h2>Flags and warnings</h2>
      <ul ref={list} className="race__warnings" role="status">
        {flags.map(({ number, flag }) => (
          <li key={number} data-flag={flag}>
            {flag === 'yellow' ? 'Yellow' : 'Green'} S{number}
          </li>
        ))}
        <Warnings />
      </ul>
    </section>
  );
}
