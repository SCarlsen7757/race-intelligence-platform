import type { ComponentType } from 'react';
import { formatLapTime, formatSigned, NOT_REPORTED } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import type { TowerRow } from '../live/contracts';
import type { ChartProps, Size } from '../layout/catalogue';
import type { ChartPart } from '../layout/parts';
import { useSim } from '../sim/sim';
import { Figure } from './Figure';
import { formatPitWindow } from './formatPitWindow';
import { NEEDS_COLLECTOR } from './needsCollector';
import { useRaceSession } from './session';
import type { SimRace } from './simRace';
import { closing, hasServed, levelOn } from './standings';
import { useFit } from './useFit';

/** One of the key figures. */
interface KeyFigure extends ChartPart {
  readonly Component: ComponentType;
  /** There is no such number outside one. */
  readonly race?: true;
}

const WARNINGS: ChartPart = {
  id: 'warnings',
  name: 'Warnings',
  about: 'What is out of the ordinary, above the numbers. Nothing when all is well.',
  fixed: true,
};

const FIGURES: readonly KeyFigure[] = [
  {
    id: 'position',
    name: 'Position',
    about: 'The place in the race, and in the class when there is more than one.',
    Component: Position,
  },
  {
    id: 'ahead',
    name: 'Car ahead',
    about: 'The seconds to it, how much that changed on the last lap, and when it would be gone.',
    race: true,
    Component: () => <Gap to="ahead" />,
  },
  {
    id: 'behind',
    name: 'Car behind',
    about: 'The same for the car behind.',
    race: true,
    Component: () => <Gap to="behind" />,
  },
  {
    id: 'laps-left',
    name: 'Laps left',
    about: 'With the lap in progress. An estimate when the race ends on the clock.',
    race: true,
    Component: LapsLeft,
  },
  { id: 'best-lap', name: 'Best lap', about: 'The best valid one.', Component: BestLap },
  {
    id: 'last-lap',
    name: 'Last lap',
    about: 'With how far it was from the best one, or that it did not count.',
    Component: LastLap,
  },
];

export const figureParts = ({ figures }: SimRace): readonly ChartPart[] => [
  WARNINGS,
  ...FIGURES,
  ...figures,
];

/** In a race the laps have a chart of their own. */
export const usualFigures = (parts: readonly ChartPart[], isRace: boolean): readonly string[] =>
  parts.map(({ id }) => id).filter((id) => !isRace || (id !== 'best-lap' && id !== 'last-lap'));

/** Two rows of three below the warnings fit in the size that the chart has by itself. */
export const leastFigures = (show: readonly string[]): Size => {
  const warnings = show.includes(WARNINGS.id);
  const count = show.length - (warnings ? 1 : 0);
  return {
    width: 24 + 104 * Math.min(3, Math.max(warnings ? 2 : 1, count)),
    height: 16 + (warnings ? 65 : 0) + 55 * Math.ceil(count / 3),
  };
};

export function useAbsentFigures(): ReadonlyMap<string, string> {
  const { isRace, telemetry } = useRaceSession();
  const { figures } = useSim().race;
  return new Map([
    ...(isRace
      ? []
      : FIGURES.filter(({ race }) => race).map(({ id }) => [id, 'Only in a race'] as const)),
    ...(telemetry ? [] : figures.map(({ id }) => [id, NEEDS_COLLECTOR] as const)),
  ]);
}

/** The numbers an engineer reads out, always in the same places. */
export function KeyFigures({ show }: ChartProps) {
  const { driver, lapsToGo } = useRaceSession();
  const absent = useAbsentFigures();
  const { figures } = useSim().race;
  const chosen = show.filter((id) => id !== WARNINGS.id);
  const numbers = chosen.flatMap((id) => {
    if (driver === undefined || absent.has(id)) {
      return [];
    }

    const Own = FIGURES.find((figure) => figure.id === id)?.Component;
    const Sims = figures.find((figure) => figure.id === id)?.Component;
    return Own !== undefined
      ? [<Own key={id} />]
      : Sims !== undefined
        ? [<Sims key={id} driverKey={driver.row.driverKey} lapsToGo={lapsToGo} />]
        : [];
  });

  return (
    <div className="key-figures">
      {show.includes(WARNINGS.id) && <WarningStrip />}
      {driver === undefined ? (
        <p className="race__state">Not in the timing</p>
      ) : numbers.length === 0 ? (
        chosen.length > 0 && <p className="race__state">{absent.get(chosen[0]!)}</p>
      ) : (
        <dl className="figures">{numbers}</dl>
      )}
    </div>
  );
}

function WarningStrip() {
  const list = useFit<HTMLUListElement>();
  // Only what is new is read out, and it stays a list of several things. Each is `aria-atomic`, or a new
  // number would be read out alone.
  return (
    <ul ref={list} className="race__warnings" aria-live="polite">
      <Warnings />
    </ul>
  );
}

const PIT_WINDOW = 'pit-window';
const PENALTY = 'penalty';

/** What can be out of the ordinary, the most important first. */
export const warningParts = ({ warnings }: SimRace): readonly ChartPart[] => [
  {
    id: PIT_WINDOW,
    name: 'Pit window',
    about: 'When the stop that everybody has to make can be made, and whether it is.',
    fixed: true,
  },
  { id: PENALTY, name: 'Penalty', about: 'The driver has one to serve.', fixed: true },
  ...warnings,
];

/** Those of the simulator are only known with telemetry. */
export function useAbsentWarnings(): ReadonlyMap<string, string> {
  const { telemetry } = useRaceSession();
  const { warnings } = useSim().race;
  return new Map(telemetry ? [] : warnings.map(({ id }) => [id, NEEDS_COLLECTOR]));
}

/** List items for only what is out of the ordinary, so most of the time there are none. */
export function Warnings({ show }: { show?: readonly string[] }) {
  const { warnings } = useSim().race;
  const has = (id: string) => show?.includes(id) !== false;
  const { state, driver, telemetry } = useRaceSession();
  const pitWindow = formatPitWindow(
    state?.pitWindow ?? null,
    driver !== undefined && hasServed(driver.row),
  );

  return (
    <>
      {has(PIT_WINDOW) && pitWindow !== null && <li>{pitWindow}</li>}
      {has(PENALTY) && (driver?.row.penaltyCount ?? 0) > 0 && <li>Penalty</li>}
      {telemetry &&
        driver !== undefined &&
        warnings
          .filter(({ id }) => has(id))
          .map(({ id, Component }) => <Component key={id} driverKey={driver.row.driverKey} />)}
    </>
  );
}

export function Position() {
  const { standings, driver, classes, placesInClass } = useRaceSession();
  const place = driver && placesInClass.get(driver.row.driverKey);
  const field = [
    // One car alone can be anywhere: an old session was stored without the others.
    standings.length > 1 ? `of ${standings.length}` : null,
    classes.size > 0 && place !== undefined ? `${place} in class` : null,
  ].filter((part) => part !== null);

  return (
    <Figure name="Position" details={driver && [field.join(', ')]}>
      {driver?.row.position ?? NOT_REPORTED}
    </Figure>
  );
}

export function LapsLeft() {
  const { lapsToGo, end } = useRaceSession();

  return (
    <Figure
      name="Laps left"
      details={
        lapsToGo === null || end === null ? [] : ['laps' in end ? `of ${end.laps}` : 'estimate']
      }
    >
      {lapsToGo === null ? NOT_REPORTED : Math.ceil(lapsToGo)}
    </Figure>
  );
}

export function BestLap() {
  return <Figure name="Best lap">{formatLapTime(useRaceSession().driver?.row.bestLapMs)}</Figure>;
}

/** A lap that did not count is not the best one, however fast it was. */
function againstBest({ bestLapMs: best, previousLapMs: last, previousLapValid }: TowerRow) {
  if (last == null || last < 0) {
    return null;
  }
  if (previousLapValid === false) {
    return 'not valid';
  }
  if (best == null || best < 0) {
    return null;
  }

  const behind = last - best;
  return Math.abs(behind) <= BEST_TOLERANCE_MS
    ? 'the best one'
    : behind > 0
      ? `${formatSigned(behind / 1000, 3)} s on the best`
      : null;
}

export function LastLap() {
  const { row } = useRaceSession().driver ?? {};
  const last = row?.previousLapMs;

  return (
    <Figure name="Last lap" details={row && [againstBest(row)]}>
      {formatLapTime(last)}
    </Figure>
  );
}

/** Less than this in a lap is no change. */
const SAME = 0.05;

/** The seconds to the next car. The one of the two that is behind has the interval. */
export function Gap({ to }: { to: 'ahead' | 'behind' }) {
  const { standings, race, driver, lapsToGo } = useRaceSession();
  const name = to === 'ahead' ? 'Car ahead' : 'Car behind';
  const other = driver && standings[standings.indexOf(driver) + (to === 'ahead' ? -1 : 1)];
  if (driver === undefined || other === undefined || other.car === null) {
    return <Figure name={name}>{NOT_REPORTED}</Figure>;
  }

  const { interval } = to === 'ahead' ? driver : other;
  const closer = closing(race, driver.row.driverKey, other.row.driverKey);
  const inPits = other.row.inPitLane === true;
  const changes = !inPits && closer !== null && Math.abs(closer) >= SAME;
  const level = changes ? levelOn(race, driver.row.driverKey, other.row.driverKey, lapsToGo) : null;

  return (
    <Figure
      name={name}
      details={[
        other.row.displayName,
        inPits
          ? 'in the pits'
          : changes &&
            `${Math.abs(closer).toFixed(1)} s a lap ${closer > 0 ? 'closer' : 'further'}`,
        level !== null && `level on lap ${level}`,
      ]}
    >
      {interval == null ? NOT_REPORTED : interval.toFixed(1)}
    </Figure>
  );
}
