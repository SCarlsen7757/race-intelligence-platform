import { useMemo } from 'react';
import { useSim } from '../sim/sim';
import { NOT_REPORTED } from '../format/format';
import { placesOf } from './RaceBook';
import { useRaceSession } from './session';

const NOBODY: readonly never[] = [];

/** What has happened in the race, newest first. */
export function Happenings() {
  const { race, selected, standings, telemetry } = useRaceSession();
  const { useHappenings } = useSim().race;
  const own = useHappenings(selected);
  const { story } = race;
  const list = useMemo(
    () =>
      [
        ...story.happenings.filter(
          ({ minor, driverKey }) => minor !== true || driverKey === selected,
        ),
        ...placesOf(selected, story.laps.get(selected) ?? NOBODY),
        ...(telemetry ? own : NOBODY),
      ].sort((a, b) => b.at - a.at),
    [story, selected, own, telemetry],
  );
  if (list.length === 0) {
    return <p className="race__state">Nothing yet</p>;
  }

  const names = new Map(standings.map(({ row }) => [row.driverKey, row.displayName]));
  return (
    <table className="happenings">
      <thead>
        <tr>
          <th scope="col">Lap</th>
          <th scope="col">Driver</th>
          <th scope="col">What happened</th>
        </tr>
      </thead>
      <tbody>
        {list.map(({ at, lap, driverKey, what }) => (
          <tr key={`${at} ${driverKey} ${what}`}>
            <td>{lap ?? NOT_REPORTED}</td>
            <td>
              {driverKey === null ? (
                ''
              ) : driverKey === selected ? (
                <b>{names.get(driverKey)}</b>
              ) : (
                names.get(driverKey)
              )}
            </td>
            <td>{what}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
