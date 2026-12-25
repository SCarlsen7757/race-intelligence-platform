import { useMemo } from 'react';
import type { ChartProps } from '../layout/catalogue';
import { useSim } from '../sim/sim';
import { NOT_REPORTED } from '../format/format';
import { placesOf } from './RaceBook';
import { useRaceSession } from './session';

const NOBODY: readonly never[] = [];

/** What has happened in the race, newest first. */
export function Happenings({ show }: ChartProps) {
  const { race, selected, telemetry } = useRaceSession();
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
      ]
        .filter(({ kind }) => show.includes(kind))
        .sort((a, b) => b.at - a.at),
    [story, selected, own, telemetry, show],
  );
  if (list.length === 0) {
    return <p className="race__state">Nothing yet</p>;
  }

  const { names } = story;
  return (
    <table className="happenings fits">
      <thead>
        <tr>
          <th scope="col" className="happenings__lap">
            Lap
          </th>
          <th scope="col">Driver</th>
          <th scope="col">What happened</th>
        </tr>
      </thead>
      <tbody>
        {list.map(({ at, lap, driverKey, what }) => (
          <tr key={`${at} ${driverKey} ${what}`}>
            <td className="happenings__lap">{lap ?? NOT_REPORTED}</td>
            <td>
              {driverKey === null ? (
                ''
              ) : driverKey === selected ? (
                <b>{names.get(driverKey)}</b>
              ) : (
                names.get(driverKey)
              )}
            </td>
            <td className="happenings__what">{what}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
