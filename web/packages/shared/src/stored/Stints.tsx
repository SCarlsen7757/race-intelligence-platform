import { formatLapTime } from '../format/format';
import { useStoredRace } from './session';

/** When everybody stopped, and how fast they were in between. */
export function Stints() {
  const { cars, driver, select } = useStoredRace();
  const all = cars.flatMap(({ stints }) => stints);
  const first = Math.min(...all.map(({ from }) => from));
  const laps = Math.max(...all.map(({ to }) => to)) + 1 - first;
  const share = (count: number) => `${(count / laps) * 100}%`;

  return (
    <table className="stints fits">
      <caption className="visually-hidden">Stints</caption>
      <thead>
        <tr>
          <th scope="col">Driver</th>
          <th scope="col">Stints</th>
          <th scope="col">In the pits</th>
        </tr>
      </thead>
      <tbody>
        {cars.map((car) => (
          <tr key={car.key} data-selected={car === driver} onClick={() => select(car.key)}>
            <th scope="row">
              <button type="button" aria-pressed={car === driver} title={car.displayName}>
                {car.displayName}
              </button>
            </th>
            <td className="stints__bars">
              <ol>
                {car.stints.map(({ from, to, paceMs }, i) => (
                  <li
                    key={from}
                    style={{
                      width: share(to - from + 1),
                      // One who was first seen later than the others starts there.
                      ...(i === 0 && { marginLeft: share(from - first) }),
                    }}
                  >
                    <b>{to - from + 1}</b>
                    <span className="visually-hidden"> laps</span>
                    {paceMs !== null && <span> {formatLapTime(paceMs)}</span>}
                  </li>
                ))}
              </ol>
            </td>
            <td>{inPits(car.pitVisits)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/** Whole seconds, because the pit lane is only looked at twice a second. */
const inPits = (visits: readonly { readonly seconds: number }[]): string =>
  visits.length === 0
    ? ''
    : `${Math.round(visits.reduce((sum, { seconds }) => sum + seconds, 0))} s`;
