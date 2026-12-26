import { Best } from './Best';
import type { CSSProperties } from 'react';
import { formatLapTime } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import type { ChartProps } from '../layout/catalogue';
import { pick, widthOf, type ChartPart } from '../layout/parts';
import { useSim } from '../sim/sim';
import { NEEDS_COLLECTOR } from './needsCollector';
import { useRaceSession } from './session';
import type { SimRace } from './simRace';

/** The right edge of the pace chart: this much slower than the best lap. A lap with a stop is off it. */
const SLOWEST = 1.04;

/** One lap in a chart that runs down the table. */
function Pace({ lapTimeMs, best }: { lapTimeMs: number | null | undefined; best: number }) {
  const behind = lapTimeMs == null ? Infinity : (lapTimeMs / best - 1) / (SLOWEST - 1);
  const isDrawn = behind >= 0 && behind <= 1;

  return (
    <td className="laps-driven__pace">
      <span>{isDrawn && <i style={{ left: `${behind * 100}%` }} />}</span>
      {isDrawn && (
        <span className="visually-hidden">
          {(behind * (SLOWEST - 1) * 100).toFixed(1)} % behind
        </span>
      )}
    </td>
  );
}

const OWN: readonly ChartPart[] = [
  { id: 'lap', name: 'Lap', about: 'Its number.', always: true, width: 40 },
  { id: 'time', name: 'Time', about: 'With whether the lap counted.', width: 110 },
  {
    id: 'pace',
    name: 'Pace',
    about:
      'How far each lap is behind the best one, up to 4 %. Laps with a stop and laps that are not valid are not drawn.',
    width: 76,
  },
];

/** The columns, with those of the simulator. */
export const lapParts = ({ lapColumns }: Pick<SimRace, 'lapColumns'>): readonly ChartPart[] => [
  ...OWN,
  ...lapColumns,
];

export function useAbsentLapColumns(): ReadonlyMap<string, string> {
  const { lapColumns } = useSim().race;
  const { telemetry } = useRaceSession();
  return new Map(telemetry ? [] : lapColumns.map(({ id }) => [id, NEEDS_COLLECTOR]));
}

/** The laps of one driver, newest first. What the game knows about a lap is for cars with telemetry. */
export function LapsDriven({ show }: ChartProps) {
  const { lapColumns, useLapCells } = useSim().race;
  const { selected, telemetry, laps, driver } = useRaceSession();
  const cells = useLapCells(selected);
  const isOwn = (id: string) => OWN.some((column) => column.id === id);
  const columns = pick(lapParts({ lapColumns }), show).filter(({ id }) => telemetry || isOwn(id));
  // Null when the last stop has not been seen.
  const stintFrom = driver?.car?.stintFrom ?? null;
  const best = Math.min(
    ...laps.map((lap) => (lap.valid === false ? Infinity : (lap.lapTimeMs ?? Infinity))),
  );

  return (
    <div
      className="laps-driven fits"
      style={{ '--chosen-wide': widthOf(columns, show) } as CSSProperties}
    >
      <table>
        <caption className="visually-hidden">Laps, newest first</caption>
        <thead>
          <tr>
            {columns.map(({ id, name }) => (
              <th key={id} scope="col" className={isOwn(id) ? `laps-driven__${id}` : undefined}>
                {name}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {[...laps]
            .sort((a, b) => b.lapNumber - a.lapNumber)
            .map(({ lapNumber, lapTimeMs, valid }) => (
              <tr
                key={lapNumber}
                data-stint={stintFrom === lapNumber}
                data-old={stintFrom !== null && lapNumber < stintFrom}
              >
                {columns.map(({ id }) => {
                  switch (id) {
                    case 'lap':
                      return (
                        <th key={id} scope="row" className="laps-driven__lap">
                          {lapNumber}
                        </th>
                      );
                    case 'time':
                      return (
                        <td key={id}>
                          <Best
                            when={
                              valid !== false &&
                              lapTimeMs != null &&
                              lapTimeMs <= best + BEST_TOLERANCE_MS
                            }
                          >
                            {formatLapTime(lapTimeMs)}
                          </Best>
                          {valid === false && ' '}
                          {valid === false && <small>not valid</small>}
                        </td>
                      );
                    case 'pace':
                      return (
                        <Pace key={id} lapTimeMs={valid === false ? null : lapTimeMs} best={best} />
                      );
                    default:
                      return <td key={id}>{cells(id, lapNumber)}</td>;
                  }
                })}
              </tr>
            ))}
        </tbody>
      </table>
    </div>
  );
}
