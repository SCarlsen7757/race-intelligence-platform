import { formatFinishStatus, formatLapTime, NOT_REPORTED } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import { ClassMark } from './ClassMark';
import type { Standing } from './standings';

interface TimingTableProps {
  standings: readonly Standing[];
  classes: ReadonlyMap<string, number>;
  selected: string | null;
  /** The cars a driver would come out between. */
  near: readonly string[];
  isRace: boolean;
  onSelect: (driverKey: string) => void;
}

const seconds = (value: number | null) => (value === null ? NOT_REPORTED : value.toFixed(1));

/** The whole field. A race is about the gaps, and everything else is about the best lap. */
export function TimingTable({
  standings,
  classes,
  selected,
  near,
  isRace,
  onSelect,
}: TimingTableProps) {
  const best = Math.min(...standings.map(({ row }) => row.bestLapMs ?? Infinity));
  const numbered = standings.some(({ row }) => row.carNumber != null);

  return (
    <table className="timing" data-race={isRace}>
      <thead>
        <tr>
          <th scope="col">Pos</th>
          {classes.size > 0 && (
            <th scope="col" className="timing__text">
              Class
            </th>
          )}
          {numbered && (
            <th scope="col" className="timing__number">
              Car
            </th>
          )}
          <th scope="col" className="timing__text timing__driver">
            Driver
          </th>
          <th scope="col">{isRace ? 'Leader' : 'Behind'}</th>
          <th scope="col">{isRace ? 'Interval' : 'Laps'}</th>
          <th scope="col">Last</th>
          <th scope="col">Best</th>
        </tr>
      </thead>
      <tbody>
        {standings.map((standing) => {
          const { row } = standing;
          const index = classes.get(row.simCarClassId ?? '');
          const isBest = row.bestLapMs != null && row.bestLapMs <= best + BEST_TOLERANCE_MS;

          return (
            <tr
              key={row.driverKey}
              data-selected={row.driverKey === selected}
              data-near={near.includes(row.driverKey)}
              data-out={standing.car === null}
              onClick={() => onSelect(row.driverKey)}
            >
              <td>{row.position ?? NOT_REPORTED}</td>
              {classes.size > 0 && (
                <td className="timing__text timing__class">
                  {index !== undefined && <ClassMark index={index} />} {row.positionInClass}
                </td>
              )}
              {numbered && <td className="timing__number">{row.carNumber}</td>}
              <th scope="row" className="timing__text timing__driver">
                <button type="button" aria-pressed={row.driverKey === selected}>
                  {row.tier === 'Self' ? <b>{row.displayName}</b> : row.displayName}
                  {row.tier === 'Self' && <span className="visually-hidden">, with telemetry</span>}
                </button>
              </th>
              {isRace ? (
                <Gaps {...standing} />
              ) : (
                <>
                  <td>
                    {row.bestLapMs == null || isBest
                      ? ''
                      : ((row.bestLapMs - best) / 1000).toFixed(3)}
                  </td>
                  <td>{row.inPitLane === true ? 'Pit' : row.completedLaps}</td>
                </>
              )}
              <td>{formatLapTime(row.previousLapMs)}</td>
              <td className={isBest ? 'best' : undefined}>{formatLapTime(row.bestLapMs)}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

function Gaps({ row, car, toLeader, lapsDown, interval }: Standing) {
  const finish = formatFinishStatus(row.finishStatus);

  return (
    <>
      <td>
        {car === null
          ? finish
          : interval === null && toLeader === 0
            ? ''
            : lapsDown > 0
              ? `${lapsDown} ${lapsDown === 1 ? 'lap' : 'laps'}`
              : seconds(toLeader)}
      </td>
      <td>
        {car === null
          ? ''
          : row.inPitLane === true
            ? 'Pit'
            : interval === null && toLeader === 0
              ? ''
              : seconds(interval)}
      </td>
    </>
  );
}
