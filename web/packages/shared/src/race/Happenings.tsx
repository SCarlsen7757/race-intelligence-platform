import { useMemo } from 'react';
import type { ChartProps } from '../layout/catalogue';
import { useSim } from '../sim/sim';
import { NOT_REPORTED } from '../format/format';
import { NEEDS_COLLECTOR } from './needsCollector';
import { placesOf } from './RaceBook';
import { useRaceSession } from './session';

const NOBODY: readonly never[] = [];

/** Those of the simulator are only known with telemetry. */
export function useAbsentHappenings(): ReadonlyMap<string, string> {
  const { telemetry } = useRaceSession();
  const { happenings } = useSim().race;
  return new Map(telemetry ? [] : happenings.map(({ id }) => [id, NEEDS_COLLECTOR]));
}

/** What has happened in the race, newest first. */
export function Happenings({ show }: ChartProps) {
  const { race, selected, telemetry } = useRaceSession();
  const { useHappenings } = useSim().race;
  const own = useHappenings(selected);
  const absent = useAbsentHappenings();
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
    return (
      <p className="race__state">
        {show.every((id) => absent.has(id)) ? absent.get(show[0]!) : 'Nothing yet'}
      </p>
    );
  }

  const { names } = story;
  return (
    <table className="happenings fits">
      <caption className="visually-hidden">What has happened, newest first</caption>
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
            <th scope="row" className="happenings__lap">
              {lap ?? NOT_REPORTED}
            </th>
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
