import { formatLapTime } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import { useLapHistory } from '../live/useLive';
import { useSim } from '../sim/sim';

/** The right edge of the pace chart: this much slower than the best lap. A lap with a stop is off it. */
const SLOWEST = 1.04;

/** One lap in a chart that runs down the table. */
function Pace({ lapTimeMs, best }: { lapTimeMs: number | null | undefined; best: number }) {
  const behind = lapTimeMs == null ? Infinity : (lapTimeMs / best - 1) / (SLOWEST - 1);

  return (
    <td className="laps-driven__pace" aria-hidden="true">
      <span>{behind >= 0 && behind <= 1 && <i style={{ left: `${behind * 100}%` }} />}</span>
    </td>
  );
}

/** The laps of one driver, newest first. What the game knows about a lap is for cars with telemetry. */
export function LapsDriven({
  driverKey,
  telemetry,
  stintFrom,
}: {
  driverKey: string;
  telemetry: boolean;
  /** The first lap since the last stop, or null when that has not been seen. */
  stintFrom: number | null;
}) {
  const { lapColumns, LapCells } = useSim().race;
  const laps = useLapHistory(driverKey)?.laps ?? [];
  const best = Math.min(
    ...laps.map((lap) => (lap.valid === false ? Infinity : (lap.lapTimeMs ?? Infinity))),
  );

  return (
    laps.length > 0 && (
      <div className="laps-driven">
        <table>
          <thead>
            <tr>
              <th scope="col">Lap</th>
              <th scope="col">Time</th>
              <th scope="col" className="laps-driven__pace">
                Pace
              </th>
              {telemetry &&
                lapColumns.map(({ name }) => (
                  <th key={name} scope="col">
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
                  <th scope="row">{lapNumber}</th>
                  <td
                    className={
                      valid !== false && lapTimeMs != null && lapTimeMs <= best + BEST_TOLERANCE_MS
                        ? 'best'
                        : undefined
                    }
                  >
                    {formatLapTime(lapTimeMs)}
                    {valid === false && ' '}
                    {valid === false && <small>not valid</small>}
                  </td>
                  <Pace lapTimeMs={valid === false ? null : lapTimeMs} best={best} />
                  {telemetry && <LapCells driverKey={driverKey} lapNumber={lapNumber} />}
                </tr>
              ))}
          </tbody>
        </table>
      </div>
    )
  );
}
