import { useEffect, useRef } from 'react';
import { formatFinishStatus, formatLapTime, formatSector, NOT_REPORTED } from '../format/format';
import { BEST_TOLERANCE_MS, SECTOR_COUNT, toPerSector } from '../format/sectors';
import type { TowerRow } from '../live/contracts';
import { ClassMark } from './ClassMark';
import { ComputerMark } from './ComputerMark';
import { fastestSectors } from './RaceBook';
import { useRaceSession } from './session';
import { hasServed, type Standing } from './standings';

/** Scrolls the pane that a row is in and never the page, which has other things to look at. */
function keepInView(row: HTMLElement) {
  const box = row.closest('.pane__chart');
  if (box === null) {
    return;
  }

  const { top, bottom, height } = row.getBoundingClientRect();
  const around = box.getBoundingClientRect();
  // The header lies over the first row, and a little more shows who is next.
  const above = around.top + 2 * height - top;
  const below = bottom - (around.bottom - height);
  // The sizes are those on screen, and scrolling is in the units of the chart. Not everywhere yet.
  const zoom = (box as { currentCSSZoom?: number }).currentCSSZoom ?? 1;
  if (above > 0) {
    box.scrollTop -= above / zoom;
  } else if (below > 0) {
    box.scrollTop += below / zoom;
  }
}

const seconds = (value: number | null) => (value === null ? NOT_REPORTED : value.toFixed(1));

/** The whole field. A race is about the gaps, and everything else is about the best lap. */
export function TimingTable() {
  const { race, standings, classes, selected, select, isRace, stop } = useRaceSession();
  // The cars that the driver would come out between.
  const near = [stop.rejoin?.ahead, stop.rejoin?.behind].map((next) => next?.car.row.driverKey);
  const best = Math.min(...standings.map(({ row }) => row.bestLapMs ?? Infinity));
  const bestSectors = isRace ? null : fastestSectors(race.story);
  const chosen = standings.findIndex(({ row }) => row.driverKey === selected);
  const table = useRef<HTMLTableElement>(null);
  useEffect(() => {
    const row = table.current!.tBodies[0]!.rows[chosen];
    if (row !== undefined) {
      keepInView(row);
    }
  }, [chosen]);
  const numbered = standings.some(({ row }) => row.carNumber != null);

  return (
    <table ref={table} className="timing fits" data-race={isRace}>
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
          {bestSectors?.map((_, i) => (
            <th key={i} scope="col" className="timing__more">
              {`S${i + 1}`}
            </th>
          ))}
          {isRace && (
            <th scope="col" className="timing__more">
              Stops
            </th>
          )}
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
              onClick={() => select(row.driverKey)}
            >
              <td>{row.position ?? NOT_REPORTED}</td>
              {classes.size > 0 && (
                <td className="timing__text timing__class">
                  {index !== undefined && <ClassMark index={index} />} {row.positionInClass}
                </td>
              )}
              {numbered && <td className="timing__number">{row.carNumber}</td>}
              <th scope="row" className="timing__text timing__driver">
                <div className="timing__name">
                  <button type="button" aria-pressed={row.driverKey === selected}>
                    {row.tier === 'Self' ? <b>{row.displayName}</b> : row.displayName}
                    {row.tier === 'Self' && (
                      <span className="visually-hidden">, with telemetry</span>
                    )}
                  </button>
                  {row.isComputer && <ComputerMark />}
                </div>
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
              {bestSectors !== null && <Sectors row={row} best={bestSectors} />}
              {isRace && <td className="timing__more">{stopsOf(row)}</td>}
              <td>
                {row.previousLapValid === false ? (
                  <s>
                    {formatLapTime(row.previousLapMs)}
                    <span className="visually-hidden"> not valid</span>
                  </s>
                ) : (
                  formatLapTime(row.previousLapMs)
                )}
              </td>
              <td className={isBest ? 'best' : undefined}>{formatLapTime(row.bestLapMs)}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

/** How many stops, and whether the one that everybody has to make is done. */
const stopsOf = (row: TowerRow): string =>
  [row.pitStopCount || null, hasServed(row) ? 'done' : null]
    .filter((part) => part !== null)
    .join(', ');

/** Of the lap in progress as soon as it has one, and until then of the last lap. */
function Sectors({ row, best }: { row: TowerRow; best: readonly (number | null)[] }) {
  const sectors = toPerSector(
    row.currentSectorMs[0] == null ? row.previousSectorMs : row.currentSectorMs,
  );

  return Array.from({ length: SECTOR_COUNT }, (_, i) => {
    const time = sectors[i] ?? null;
    const fastest = best[i] ?? null;
    const isBest = time !== null && fastest !== null && time <= fastest + BEST_TOLERANCE_MS;

    return (
      <td key={i} className={isBest ? 'timing__more best' : 'timing__more'}>
        {time === null ? '' : formatSector(time)}
      </td>
    );
  });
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
