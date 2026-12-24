import { formatLapTime, formatSigned, NOT_REPORTED } from '../format/format';
import { BEST_TOLERANCE_MS } from '../format/sectors';
import type { TowerRow } from '../live/contracts';
import { useSim } from '../sim/sim';
import { formatPitWindow } from '../tower/PitWindowBanner';
import { Figure } from './Figure';
import { useRaceSession } from './session';
import { closing, levelOn } from './standings';

/** The numbers an engineer reads out, always in the same places. */
export function KeyFigures() {
  const { driver, isRace, lapsToGo } = useRaceSession();
  const { Figures } = useSim().race;

  return (
    <>
      <ul className="race__warnings" role="status">
        <Warnings />
      </ul>
      {driver === undefined ? (
        <p className="race__state">Not in the timing</p>
      ) : (
        <dl className="figures">
          <Position />
          {isRace ? (
            <>
              <Gap to="ahead" />
              <Gap to="behind" />
              <LapsLeft />
            </>
          ) : (
            <>
              <BestLap />
              <LastLap />
            </>
          )}
          <Figures driverKey={driver.row.driverKey} lapsToGo={lapsToGo} />
        </dl>
      )}
    </>
  );
}

const STOP_REQUESTED = 1;

/** List items for only what is out of the ordinary, so most of the time there are none. */
export function Warnings() {
  const { Warnings: SimWarnings } = useSim().race;
  const { state, driver, telemetry } = useRaceSession();
  const pitWindow = formatPitWindow(state?.pitWindow ?? null);

  return (
    <>
      {pitWindow !== null && <li>{pitWindow}</li>}
      {driver?.row.pitLaneState === STOP_REQUESTED && <li>Stop requested</li>}
      {(driver?.row.penaltyCount ?? 0) > 0 && <li>Penalty</li>}
      {telemetry && driver !== undefined && <SimWarnings driverKey={driver.row.driverKey} />}
    </>
  );
}

export function Position() {
  const { standings, driver, classes } = useRaceSession();
  const field = [
    // One car alone can be anywhere: an old session was stored without the others.
    standings.length > 1 ? `of ${standings.length}` : null,
    classes.size > 0 && driver?.row.positionInClass != null
      ? `${driver.row.positionInClass} in class`
      : null,
  ].filter((part) => part !== null);

  return (
    <Figure name="Position" detail={driver && field.join(', ')}>
      {driver?.row.position ?? NOT_REPORTED}
    </Figure>
  );
}

export function LapsLeft() {
  const { lapsToGo, end } = useRaceSession();

  return (
    <Figure
      name="Laps left"
      detail={
        lapsToGo === null || end === null
          ? undefined
          : 'laps' in end
            ? `of ${end.laps}`
            : 'estimate'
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
    <Figure name="Last lap" detail={row && againstBest(row)}>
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
      detail={
        <>
          {other.row.displayName}
          <br />
          {inPits
            ? 'in the pits'
            : changes &&
              `${Math.abs(closer).toFixed(1)} s a lap ${closer > 0 ? 'closer' : 'further'}`}
          {level !== null && <span className="figure__more">level on lap {level}</span>}
        </>
      }
    >
      {interval == null ? NOT_REPORTED : interval.toFixed(1)}
    </Figure>
  );
}
