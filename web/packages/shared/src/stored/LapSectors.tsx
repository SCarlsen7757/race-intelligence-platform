import { formatLapTime, formatSector } from '../format/format';
import { SECTOR_COUNT, toPerSector } from '../format/sectors';
import { isBest } from '../race/BestSectors';
import { useStoredRace } from './session';

/** Every lap of the driver, with the best of each sector and the lap that those would make. */
export function LapSectors() {
  const { timing, driver } = useStoredRace();
  const { laps, bestLapMs, bestSectors, possibleMs, pitVisits } = driver;
  const numbers = Array.from({ length: timing ? SECTOR_COUNT : 0 }, (_, i) => i);
  const pit = (lap: number) =>
    pitVisits.find(({ inLap, outLap }) => lap === inLap || lap === outLap);

  return (
    <table className="lap-sectors">
      <thead>
        <tr>
          <th scope="col">Lap</th>
          <th scope="col">Time</th>
          {numbers.map((i) => (
            <th key={i} scope="col">{`S${i + 1}`}</th>
          ))}
          {timing && <th scope="col">Pos</th>}
          <th scope="col" className="lap-sectors__note" />
        </tr>
      </thead>
      <tbody>
        {possibleMs !== null && (
          <tr className="lap-sectors__possible">
            <th scope="row">Possible</th>
            <td>{formatLapTime(possibleMs)}</td>
            {bestSectors.map((sector, i) => (
              <td key={i}>{formatSector(sector)}</td>
            ))}
            <td />
            <td />
          </tr>
        )}
        {laps.map(({ lapNumber, lapTimeMs, sectorMs, position, isValid }) => {
          const sectors = toPerSector(sectorMs);
          const valid = isValid !== false;
          const visit = pit(lapNumber);

          return (
            <tr key={lapNumber} data-invalid={!valid}>
              <th scope="row">{lapNumber}</th>
              <td className={valid && isBest(lapTimeMs, bestLapMs) ? 'best' : undefined}>
                {formatLapTime(lapTimeMs)}
              </td>
              {numbers.map((i) => (
                <td
                  key={i}
                  className={valid && isBest(sectors[i], bestSectors[i]) ? 'best' : undefined}
                >
                  {formatSector(sectors[i])}
                </td>
              ))}
              {timing && <td>{position}</td>}
              <td className="lap-sectors__note">
                {[
                  !valid && 'Not valid',
                  visit !== undefined &&
                    (visit.inLap === lapNumber
                      ? `${visit.stopped ? 'In' : 'Drove through'}, ${Math.round(visit.seconds)} s`
                      : 'Out'),
                ]
                  .filter(Boolean)
                  .join(', ')}
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
