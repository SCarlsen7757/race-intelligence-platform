import type { ReactNode } from 'react';
import { Warnings } from './KeyFigures';
import { useRaceSession } from './session';

/** One figure as large as its pane, to be read from across the room. */
export function Board({ children }: { children: ReactNode }) {
  return <dl className="board">{children}</dl>;
}

/** Yellow sectors and everything else out of the ordinary. Empty when all is well. */
export function BoardWarnings() {
  const { race, stale } = useRaceSession();
  // Without news, a sector that was green can be yellow again.
  const flags = stale ? race.flags.filter(({ flag }) => flag === 'yellow') : race.flags;

  return (
    <section className="board board--warnings" aria-label="Flags and warnings">
      <h2>Flags and warnings</h2>
      <ul className="race__warnings" role="status">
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
