import { Best } from '../race/Best';
import { formatFinishStatus, formatLapTime, NOT_REPORTED } from '../format/format';
import { isBest } from '../race/BestSectors';
import { ClassMark } from '../race/ClassMark';
import { ComputerMark } from '../race/ComputerMark';
import { least } from '../race/least';
import { behindWinner, hasTelemetry, type CarReport } from './raceReport';
import { useStoredRace } from './session';

/** Where everybody finished, how far behind, and where they started. */
export function Result() {
  const { cars, classes, driver, select } = useStoredRace();
  const best = least(...cars.map(({ bestLapMs }) => bestLapMs));

  return (
    <table className="timing fits">
      <caption className="visually-hidden">Result</caption>
      <thead>
        <tr>
          <th scope="col">Pos</th>
          {classes.size > 0 && (
            <th scope="col" className="timing__text">
              Class
            </th>
          )}
          <th scope="col" className="timing__text timing__driver">
            Driver
          </th>
          <th scope="col">Behind</th>
          <th scope="col">Grid</th>
          <th scope="col" className="timing__more">
            Laps
          </th>
          <th scope="col" className="timing__stops">
            Stops
          </th>
          <th scope="col">Best</th>
        </tr>
      </thead>
      <tbody>
        {cars.map((car, i) => {
          const index = classes.get(car.simCarClassId ?? '');
          const chosen = car === driver;

          return (
            <tr
              key={car.key}
              data-selected={chosen}
              data-out={!car.finished}
              onClick={() => select(car.key)}
            >
              <td>{i + 1}</td>
              {classes.size > 0 && (
                <td className="timing__text">
                  {index !== undefined && <ClassMark index={index} id={car.simCarClassId} />}{' '}
                  {placeInClass(cars, i)}
                </td>
              )}
              <th scope="row" className="timing__text timing__driver">
                <div className="timing__name">
                  <button type="button" aria-pressed={chosen} title={car.displayName}>
                    {hasTelemetry(car) ? <b>{car.displayName}</b> : car.displayName}
                    {hasTelemetry(car) && <span className="visually-hidden">, with telemetry</span>}
                  </button>
                  {car.isComputer && <ComputerMark />}
                </div>
              </th>
              <td>{i === 0 ? '' : behind(cars[0]!, car)}</td>
              <td>{car.gridPosition ?? NOT_REPORTED}</td>
              <td className="timing__more">{car.lapsDone}</td>
              <td className="timing__stops">
                {car.pitVisits.filter(({ stopped }) => stopped).length}
              </td>
              <td>
                <Best when={isBest(car.bestLapMs, best)}>{formatLapTime(car.bestLapMs)}</Best>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

/** By this order, so that the two always agree. */
const placeInClass = (cars: readonly CarReport[], at: number): number =>
  cars.slice(0, at + 1).filter(({ simCarClassId }) => simCarClassId === cars[at]!.simCarClassId)
    .length;

function behind(winner: CarReport, car: CarReport): string {
  const out = car.finished ? '' : formatFinishStatus(car.finishStatus);
  if (out !== '') {
    return out;
  }

  const gap = behindWinner(winner, car);
  return gap === null
    ? NOT_REPORTED
    : 'laps' in gap
      ? `${gap.laps} ${gap.laps === 1 ? 'lap' : 'laps'}`
      : gap.seconds.toFixed(1);
}
