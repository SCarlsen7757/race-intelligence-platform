import { formatLapTime, NOT_REPORTED } from '../format/format';
import { useSim } from '../sim/sim';
import { formatPitWindow } from '../tower/PitWindowBanner';
import { Figure } from './Figure';
import type { RaceState } from './RaceTracker';
import { useRaceSession } from './session';
import { closing, type Standing } from './standings';

/** The numbers an engineer reads out, always in the same places. */
export function KeyFigures() {
  return (
    <>
      <Warnings />
      <Figures />
    </>
  );
}

/** Only what is out of the ordinary, so most of the time there is nothing. */
function Warnings() {
  const { Warnings: SimWarnings } = useSim().race;
  const { state, driver, telemetry } = useRaceSession();
  const pitWindow = formatPitWindow(state?.pitWindow ?? null);

  return (
    <ul className="race__warnings" role="status">
      {pitWindow !== null && <li>{pitWindow}</li>}
      {(driver?.row.penaltyCount ?? 0) > 0 && <li>Penalty</li>}
      {telemetry && driver !== undefined && <SimWarnings driverKey={driver.row.driverKey} />}
    </ul>
  );
}

function Figures() {
  const { standings, race, driver, classes, lapsToGo: toGo, end, isRace } = useRaceSession();
  const { Figures: SimFigures } = useSim().race;
  if (driver === undefined) {
    return <p className="race__state">Not in the timing</p>;
  }

  const { row } = driver;
  const at = standings.indexOf(driver);
  const field = [
    // One car alone can be anywhere: an old session was stored without the others.
    standings.length > 1 ? `of ${standings.length}` : null,
    classes.size > 0 && row.positionInClass != null ? `${row.positionInClass} in class` : null,
  ].filter((part) => part !== null);

  return (
    <dl className="figures">
      <Figure name="Position" detail={field.join(', ')}>
        {row.position ?? NOT_REPORTED}
      </Figure>
      {isRace ? (
        <>
          <Gap name="Car ahead" race={race} driver={driver} other={standings[at - 1]} of={driver} />
          <Gap
            name="Car behind"
            race={race}
            driver={driver}
            other={standings[at + 1]}
            of={standings[at + 1]}
          />
          <Figure
            name="Laps left"
            detail={
              toGo === null || end === null
                ? undefined
                : 'laps' in end
                  ? `of ${end.laps}`
                  : 'estimate'
            }
          >
            {toGo === null ? NOT_REPORTED : Math.ceil(toGo)}
          </Figure>
        </>
      ) : (
        <>
          <Figure name="Best lap">{formatLapTime(row.bestLapMs)}</Figure>
          <Figure name="Last lap">{formatLapTime(row.previousLapMs)}</Figure>
        </>
      )}
      <SimFigures driverKey={row.driverKey} lapsToGo={toGo} />
    </dl>
  );
}

/** Less than this in a lap is no change. */
const SAME = 0.05;

function Gap({
  name,
  race,
  driver,
  other,
  of,
}: {
  name: string;
  race: RaceState;
  driver: Standing;
  other: Standing | undefined;
  /** The one of the two that is behind, and so has the interval. */
  of: Standing | undefined;
}) {
  if (other === undefined || other.car === null) {
    return <Figure name={name}>{NOT_REPORTED}</Figure>;
  }

  const closer = closing(race, driver.row.driverKey, other.row.driverKey);

  return (
    <Figure
      name={name}
      detail={
        <>
          {other.row.displayName}
          <br />
          {other.row.inPitLane === true
            ? 'in the pits'
            : closer !== null &&
              Math.abs(closer) >= SAME &&
              `${Math.abs(closer).toFixed(1)} s a lap ${closer > 0 ? 'closer' : 'further'}`}
        </>
      }
    >
      {of?.interval == null ? NOT_REPORTED : of.interval.toFixed(1)}
    </Figure>
  );
}
