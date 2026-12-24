import { formatLapTime, formatSector } from '../format/format';
import { BEST_TOLERANCE_MS, computeSessionBests, toPerSector } from '../format/sectors';
import { useRaceSession } from './session';

/** Everybody's best sectors, and the lap they make together. */
export function BestSectors() {
  const { standings, selected, select } = useRaceSession();
  const bests = computeSessionBests(standings.map(({ row }) => row));
  const drivers = standings
    .map(({ row }) => {
      const sectors = toPerSector(row.bestSectorMs);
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
          {bests.sectorMs.map((_, i) => (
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
              <td key={i} className={isBest(sector, bests.sectorMs[i]) ? 'best' : undefined}>
                {formatSector(sector)}
              </td>
            ))}
            <td>{formatLapTime(possible)}</td>
            <td className={isBest(row.bestLapMs, bests.lapMs) ? 'best' : undefined}>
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
