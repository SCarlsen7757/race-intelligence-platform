import { formatLapTime, formatSector } from '../format/format';
import { BEST_TOLERANCE_MS, SECTOR_COUNT } from '../format/sectors';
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

/** Everybody's best sectors, and the lap they make together. */
export function BestSectors() {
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
    />
  );
}

export function SectorTable({
  drivers,
  selected,
  select,
}: {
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
    <table className="best-sectors fits">
      <thead>
        <tr>
          <th scope="col">Driver</th>
          {numbers.map((i) => (
            <th key={i} scope="col">{`S${i + 1}`}</th>
          ))}
          <th scope="col">Together</th>
          <th scope="col">Best lap</th>
        </tr>
      </thead>
      <tbody>
        {rows.map(({ key, name, isComputer, sectors, possible, bestLapMs }) => (
          <tr key={key} data-selected={key === selected} onClick={() => select(key)}>
            <th scope="row">
              <div className="timing__name">
                <span>{name}</span> {isComputer && <ComputerMark />}
              </div>
            </th>
            {numbers.map((i) => (
              <td key={i} className={isBest(sectors[i], fastest[i]) ? 'best' : undefined}>
                {formatSector(sectors[i])}
              </td>
            ))}
            <td>{formatLapTime(possible)}</td>
            <td className={isBest(bestLapMs, best) ? 'best' : undefined}>
              {formatLapTime(bestLapMs)}
            </td>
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
