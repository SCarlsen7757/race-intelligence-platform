import { formatLapTime, formatSector } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import { fastestSectors } from './RaceBook';
import { useRaceSession } from './session';

/** Everybody's best sectors, and the lap they make together. */
export function BestSectors() {
  const { race, standings, selected, select } = useRaceSession();
  const { story } = race;
  const fastest = fastestSectors(story);
  const best = Math.min(...standings.map(({ row }) => row.bestLapMs ?? Infinity));
  const drivers = standings
    .map(({ row }) => {
      const own = story.sectors.get(row.driverKey);
      const sectors = fastest.map((_, i) => own?.[i] ?? null);
      return {
        row,
        sectors,
        possible: sectors.some((sector) => sector === null)
          ? null
          : sectors.reduce<number>((sum, sector) => sum + sector!, 0),
      };
    })
    .sort((a, b) => (a.possible ?? Infinity) - (b.possible ?? Infinity));

  return (
    <table className="best-sectors">
      <thead>
        <tr>
          <th scope="col">Driver</th>
          {fastest.map((_, i) => (
            <th key={i} scope="col">{`S${i + 1}`}</th>
          ))}
          <th scope="col">Together</th>
          <th scope="col">Best lap</th>
        </tr>
      </thead>
      <tbody>
        {drivers.map(({ row, sectors, possible }) => (
          <tr
            key={row.driverKey}
            data-selected={row.driverKey === selected}
            onClick={() => select(row.driverKey)}
          >
            <th scope="row">{row.displayName}</th>
            {sectors.map((sector, i) => (
              <td key={i} className={isBest(sector, fastest[i]) ? 'best' : undefined}>
                {formatSector(sector)}
              </td>
            ))}
            <td>{formatLapTime(possible)}</td>
            <td className={isBest(row.bestLapMs, best) ? 'best' : undefined}>
              {formatLapTime(row.bestLapMs)}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

const isBest = (value: number | null | undefined, best: number | null | undefined): boolean =>
  value != null && best != null && value <= best + BEST_TOLERANCE_MS;
