import type { ReactNode } from 'react';
import type { ChartProps } from '../layout/catalogue';
import type { ChartPart } from '../layout/parts';
import { warningParts, Warnings, useAbsentWarnings } from './KeyFigures';
import { useRaceSession } from './session';
import type { SimRace } from './simRace';
import { useFit } from './useFit';

/** One figure as large as its pane, to be read from across the room. */
export function Board({ children }: { children: ReactNode }) {
  return <dl className="board">{children}</dl>;
}

const SECTORS: ChartPart = {
  id: 'sectors',
  name: 'Yellow sectors',
  about: 'With the number of each. Green for three seconds when one clears.',
  fixed: true,
};

export const boardParts = (race: SimRace): readonly ChartPart[] => [SECTORS, ...warningParts(race)];

/** Yellow sectors and everything else out of the ordinary. Empty when all is well. */
export function BoardWarnings({ show }: ChartProps) {
  const { race, stale } = useRaceSession();
  const list = useFit<HTMLUListElement>();
  const absent = useAbsentWarnings();
  // Without news, a sector that was green can be yellow again.
  const flags = stale ? race.flags.filter(({ flag }) => flag === 'yellow') : race.flags;

  return (
    <section className="board board--warnings" aria-label="Flags and warnings">
      <h2>Flags and warnings</h2>
      <ul ref={list} className="race__warnings" aria-live="polite">
        {show.includes(SECTORS.id) &&
          flags.map(({ number, flag }) => (
            <li key={number} data-flag={flag}>
              {flag === 'yellow' ? 'Yellow' : 'Green'} S{number}
            </li>
          ))}
        <Warnings show={show} />
      </ul>
      {show.every((id) => absent.has(id)) && <p className="race__state">{absent.get(show[0]!)}</p>}
    </section>
  );
}
