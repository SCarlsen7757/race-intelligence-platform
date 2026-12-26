import { Best } from './Best';
import { Fragment, useEffect, useRef, type CSSProperties, type ReactNode } from 'react';
import { formatFinishStatus, formatLapTime, formatSector, NOT_REPORTED } from '../format/format';
import { BEST_TOLERANCE_MS, SECTOR_COUNT, toPerSector } from '../format/sectors';
import type { ChartProps } from '../layout/catalogue';
import { pick, widthOf, type ChartPart } from '../layout/parts';
import type { TowerRow } from '../live/contracts';
import { ClassMark } from './ClassMark';
import { ComputerMark } from './ComputerMark';
import { fastestSectors } from './RaceBook';
import { useRaceSession, type RaceSession } from './session';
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

/** What the cells need to know besides their own car. */
interface Field {
  readonly isRace: boolean;
  readonly classes: ReadonlyMap<string, number>;
  readonly placesInClass: ReadonlyMap<string, number>;
  readonly selected: string;
  /** The best lap of anybody. */
  readonly best: number;
  readonly bestSectors: readonly (number | null)[];
}

interface Column extends ChartPart {
  /** The heading and the cells. Each can be more than one. */
  readonly head: (field: Field) => ReactNode;
  readonly cell: (standing: Standing, field: Field) => ReactNode;
}

const isBestLap = ({ bestLapMs }: TowerRow, { best }: Field) =>
  bestLapMs != null && bestLapMs <= best + BEST_TOLERANCE_MS;

const COLUMNS: readonly Column[] = [
  {
    id: 'position',
    name: 'Position',
    about: 'The place of the car.',
    width: 40,
    head: () => <th scope="col">Pos</th>,
    cell: ({ row }) => <td>{row.position ?? NOT_REPORTED}</td>,
  },
  {
    id: 'class',
    name: 'Class',
    about:
      'Its logo, or its shape when there is none, and the place in it. The list by the tabs has their names. Not there when all cars are in the same one.',
    width: 54,
    head: () => (
      <th scope="col" className="timing__text">
        Class
      </th>
    ),
    cell: ({ row }, { classes, placesInClass }) => {
      const index = classes.get(row.simCarClassId ?? '');
      return (
        <td className="timing__text timing__class">
          {index !== undefined && <ClassMark index={index} id={row.simCarClassId} />}{' '}
          {placesInClass.get(row.driverKey)}
        </td>
      );
    },
  },
  {
    id: 'number',
    name: 'Car number',
    about: 'The number on the car, when the game gives one.',
    width: 44,
    head: () => (
      <th scope="col" className="timing__number">
        Car
      </th>
    ),
    cell: ({ row }) => <td className="timing__number">{row.carNumber}</td>,
  },
  {
    id: 'driver',
    name: 'Driver',
    about: 'The name. In bold, the driver sends telemetry.',
    always: true,
    width: 110,
    head: () => (
      <th scope="col" className="timing__text timing__driver">
        Driver
      </th>
    ),
    cell: ({ row }, { selected }) => (
      <th scope="row" className="timing__text timing__driver">
        <div className="timing__name">
          <button type="button" aria-pressed={row.driverKey === selected} title={row.displayName}>
            {row.tier === 'Self' ? <b>{row.displayName}</b> : row.displayName}
            {row.tier === 'Self' && <span className="visually-hidden">, with telemetry</span>}
          </button>
          {row.isComputer && <ComputerMark />}
        </div>
      </th>
    ),
  },
  {
    id: 'gap',
    name: 'Behind the leader',
    about:
      'In a race, the seconds since the leader was where the car is now, or the whole laps it is behind. Otherwise how far its best lap is from the best of all.',
    width: 56,
    head: ({ isRace }) => <th scope="col">{isRace ? 'Leader' : 'Behind'}</th>,
    cell: ({ row, car, toLeader, lapsDown, interval }, field) =>
      !field.isRace ? (
        <td>
          {row.bestLapMs == null || isBestLap(row, field)
            ? ''
            : ((row.bestLapMs - field.best) / 1000).toFixed(3)}
        </td>
      ) : (
        <td>
          {car === null
            ? formatFinishStatus(row.finishStatus)
            : interval === null && toLeader === 0
              ? ''
              : lapsDown > 0
                ? `${lapsDown} ${lapsDown === 1 ? 'lap' : 'laps'}`
                : seconds(toLeader)}
        </td>
      ),
  },
  {
    id: 'interval',
    name: 'Interval',
    about: 'The seconds to the car in front. The simulator reports it.',
    width: 62,
    head: () => <th scope="col">Interval</th>,
    cell: ({ row, car, toLeader, interval }) => (
      <td>
        {car === null
          ? ''
          : row.inPitLane === true
            ? 'Pit'
            : interval === null && toLeader === 0
              ? ''
              : seconds(interval)}
      </td>
    ),
  },
  {
    id: 'laps',
    name: 'Laps',
    about: 'How many the car has done, or that it is in the pits. In a race, only when chosen.',
    width: 46,
    head: () => <th scope="col">Laps</th>,
    cell: ({ row }) => <td>{row.inPitLane === true ? 'Pit' : row.completedLaps}</td>,
  },
  {
    id: 'sectors',
    name: 'Sectors',
    about:
      'Of the lap being driven, and of the last lap until the first sector is there. In a race, only when chosen.',
    width: 156,
    head: ({ bestSectors }) =>
      bestSectors.map((_, i) => (
        <th key={i} scope="col" className="timing__more">
          {`S${i + 1}`}
        </th>
      )),
    cell: ({ row }, { bestSectors }) => <Sectors row={row} best={bestSectors} />,
  },
  {
    id: 'stops',
    name: 'Stops',
    about: 'How many. Done means that the stop everybody has to make is made.',
    width: 60,
    head: () => (
      <th scope="col" className="timing__more">
        Stops
      </th>
    ),
    cell: ({ row }) => <td className="timing__more">{stopsOf(row)}</td>,
  },
  {
    id: 'last',
    name: 'Last lap',
    about: 'Struck through when it did not count.',
    width: 76,
    head: () => (
      <th scope="col" className="timing__last">
        Last
      </th>
    ),
    cell: ({ row }) => (
      <td className="timing__last">
        {row.previousLapValid === false ? (
          <s>
            {formatLapTime(row.previousLapMs)}
            <span className="visually-hidden"> not valid</span>
          </s>
        ) : (
          formatLapTime(row.previousLapMs)
        )}
      </td>
    ),
  },
  {
    id: 'best',
    name: 'Best lap',
    about: 'The best valid one. In another colour when nobody has a better one.',
    width: 76,
    head: () => (
      <th scope="col" className="timing__best">
        Best
      </th>
    ),
    cell: ({ row }, field) => (
      <td className="timing__best">
        <Best when={isBestLap(row, field)}>{formatLapTime(row.bestLapMs)}</Best>
      </td>
    ),
  },
];

export const TIMING_PARTS: readonly ChartPart[] = COLUMNS;

/** A race is about the gaps, and everything else is about the best lap. */
export const usualColumns = ({ isRace }: RaceSession): readonly string[] =>
  COLUMNS.map(({ id }) => id).filter((id) => !isRace || (id !== 'laps' && id !== 'sectors'));

export function useAbsentColumns(): ReadonlyMap<string, string> {
  const { isRace, classes, standings } = useRaceSession();
  const absent = new Map<string, string>();
  if (classes.size === 0) {
    absent.set('class', 'All cars are in the same one');
  }
  if (!isNumbered(standings)) {
    absent.set('number', 'Not reported');
  }
  if (!isRace) {
    absent.set('interval', 'Only in a race');
    absent.set('stops', 'Only in a race');
  }

  return absent;
}

const isNumbered = (standings: readonly Standing[]) =>
  standings.some(({ row }) => row.carNumber != null);

/** The whole field. */
export function TimingTable({ show }: ChartProps) {
  const { race, standings, classes, placesInClass, selected, select, isRace, stop } =
    useRaceSession();
  // The cars that the driver would come out between.
  const near = [stop.rejoin?.ahead, stop.rejoin?.behind].map((next) => next?.car.row.driverKey);
  const field = {
    isRace,
    classes,
    placesInClass,
    selected,
    best: Math.min(...standings.map(({ row }) => row.bestLapMs ?? Infinity)),
    bestSectors: fastestSectors(race.story),
  };
  const absent = useAbsentColumns();
  const columns = pick(COLUMNS, show).filter(({ id }) => !absent.has(id));
  const chosen = standings.findIndex(({ row }) => row.driverKey === selected);
  const table = useRef<HTMLTableElement>(null);
  useEffect(() => {
    const row = table.current!.tBodies[0]!.rows[chosen];
    if (row !== undefined) {
      keepInView(row);
    }
  }, [chosen]);

  return (
    <table
      ref={table}
      className="timing fits"
      data-race={isRace}
      style={{ '--chosen-wide': widthOf(columns, show) } as CSSProperties}
    >
      <caption className="visually-hidden">Timing</caption>
      <thead>
        <tr>
          {columns.map(({ id, head }) => (
            <Fragment key={id}>{head(field)}</Fragment>
          ))}
        </tr>
      </thead>
      <tbody>
        {standings.map((standing) => {
          const { row } = standing;

          return (
            <tr
              key={row.driverKey}
              data-selected={row.driverKey === selected}
              data-near={near.includes(row.driverKey)}
              data-out={standing.car === null}
              onClick={() => select(row.driverKey)}
            >
              {columns.map(({ id, cell }) => (
                <Fragment key={id}>{cell(standing, field)}</Fragment>
              ))}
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
      <td key={i} className="timing__more">
        <Best when={isBest}>{time === null ? '' : formatSector(time)}</Best>
      </td>
    );
  });
}
