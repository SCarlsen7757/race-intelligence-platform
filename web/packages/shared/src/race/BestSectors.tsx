import { Best } from './Best';
import type { CSSProperties } from 'react';
import { formatLapTime, formatSector } from '../format/format';
import { BEST_TOLERANCE_MS, SECTOR_COUNT } from '../format/sectors';
import type { ChartProps } from '../layout/catalogue';
import { widthOf, type ChartPart } from '../layout/parts';
import { ComputerMark } from './ComputerMark';
import { least } from './least';
import { useRaceSession } from './session';
import { together } from './together';

interface Driver {
  readonly key: string;
  readonly name: string;
  readonly isComputer: boolean;
  /** The best of each, whichever laps they are from. */
  readonly sectors: readonly (number | null)[];
  readonly bestLapMs: number | null;
}

const sector = (number: number): ChartPart => ({
  id: `s${number}`,
  name: `Sector ${number}`,
  about: 'The best one the driver has done.',
  width: 54,
});

export const SECTOR_PARTS: readonly ChartPart[] = [
  { id: 'driver', name: 'Driver', about: 'The name.', always: true, width: 110 },
  ...Array.from({ length: SECTOR_COUNT }, (_, i) => sector(i + 1)),
  {
    id: 'together',
    name: 'Together',
    about: 'The lap time if all three had been in the same lap.',
    width: 78,
  },
  { id: 'best', name: 'Best lap', about: 'The best valid one.', width: 72 },
];

/** Everybody's best sectors, and the lap they make together. */
export function BestSectors({ show }: ChartProps) {
  const { race, standings, selected, select } = useRaceSession();

  return (
    <SectorTable
      drivers={standings.map(({ row }) => ({
        key: row.driverKey,
        name: row.displayName,
        isComputer: row.isComputer,
        sectors: race.story.sectors.get(row.driverKey) ?? [],
        bestLapMs: row.bestLapMs ?? null,
      }))}
      selected={selected}
      select={select}
      show={show}
    />
  );
}

export function SectorTable({
  drivers,
  selected,
  select,
  show,
}: ChartProps & {
  drivers: readonly Driver[];
  selected: string;
  select: (key: string) => void;
}) {
  const numbers = Array.from({ length: SECTOR_COUNT }, (_, i) => i);
  const fastest = numbers.map((i) => least(...drivers.map(({ sectors }) => sectors[i])));
  const best = least(...drivers.map(({ bestLapMs }) => bestLapMs));
  const rows = drivers
    .map((driver) => ({
      ...driver,
      possible: together(numbers.map((i) => driver.sectors[i] ?? null)),
    }))
    .sort((a, b) => (a.possible ?? Infinity) - (b.possible ?? Infinity));

  return (
    <table
      className="best-sectors fits"
      style={{ '--chosen-wide': 1.1 * widthOf(SECTOR_PARTS, show) } as CSSProperties}
    >
      <caption className="visually-hidden">Best sectors, the fastest first</caption>
      <thead>
        <tr>
          {show.map((id) => (
            <th key={id} scope="col" className={`best-sectors__${id}`}>
              {id === 'driver'
                ? 'Driver'
                : id === 'together'
                  ? 'Together'
                  : id === 'best'
                    ? 'Best lap'
                    : id.toUpperCase()}
            </th>
          ))}
        </tr>
      </thead>
      <tbody>
        {rows.map(({ key, name, isComputer, sectors, possible, bestLapMs }) => (
          <tr key={key} data-selected={key === selected} onClick={() => select(key)}>
            {show.map((id) => {
              switch (id) {
                case 'driver':
                  return (
                    <th key={id} scope="row" className="best-sectors__driver">
                      <div className="timing__name">
                        <button type="button" aria-pressed={key === selected} title={name}>
                          {name}
                        </button>
                        {isComputer && <ComputerMark />}
                      </div>
                    </th>
                  );
                case 'together':
                  return <td key={id}>{formatLapTime(possible)}</td>;
                case 'best':
                  return (
                    <td key={id}>
                      <Best when={isBest(bestLapMs, best)}>{formatLapTime(bestLapMs)}</Best>
                    </td>
                  );
                default: {
                  const i = Number(id.slice(1)) - 1;
                  return (
                    <td key={id}>
                      <Best when={isBest(sectors[i], fastest[i])}>{formatSector(sectors[i])}</Best>
                    </td>
                  );
                }
              }
            })}
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Whether a time is as good as the best there is. */
export const isBest = (
  value: number | null | undefined,
  best: number | null | undefined,
): boolean => value != null && best != null && value <= best + BEST_TOLERANCE_MS;
