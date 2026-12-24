import type { ReactNode } from 'react';
import { formatLapTime, formatSigned } from '../format/format';
import { driversOf } from '../history/drivers';
import { sessionTypeName, useSim } from '../sim/sim';
import { fastestLap, sessionLabel, type LapEntry } from './comparison';
import type { StoredSessionData } from './storedSession';
import { comparable, type OtherDriver } from './useOtherSessions';

interface LapPickerProps {
  /** Whose laps they are. */
  data: StoredSessionData;
  laps: readonly LapEntry[];
  lap: LapEntry | null;
  onLap: (lap: number) => void;
  /** The laps of whoever the reference is from. */
  referenceLaps: readonly LapEntry[];
  reference: LapEntry | null;
  /** What a lap is called, which tells whose it is. */
  lapName: (lap: LapEntry) => string;
  referenceLapName: (lap: LapEntry) => string;
  onReference: (lap: number) => void;
  /** The reference is another driver's or from another session, also when that could not be read. */
  fromOther: boolean;
  /** Whose it is, once that is loaded. */
  other: StoredSessionData | null;
  /** Everybody in the other sessions. Null when they could not be read. */
  otherSessions: readonly OtherDriver[] | null;
  /** The fastest lap of somebody else, or of the driver again. */
  onOther: (recordingId: string | null) => void;
  /** Seconds, by the simulator's own lap times. */
  total: number | null;
  /** Seconds by the samples, when they say something else. */
  sampled: number | null;
  /** Beside it. */
  children: ReactNode;
}

const OWN = 'own';
const tone = (seconds: number) => (seconds > 0 ? 'lost' : 'won');

/** Which lap is compared with which, and the difference between them. */
export function LapPicker(props: LapPickerProps) {
  const { data, laps, lap, reference, referenceLaps, fromOther, other, otherSessions } = props;
  const { total, sampled } = props;
  const sim = useSim();
  const isAlone = driversOf(data.session).length < 2;
  const own = isAlone ? 'This session' : (data.driver?.displayName ?? 'Unknown driver');
  const label = ({ session, driver }: Pick<StoredSessionData, 'session' | 'driver'>) => {
    if (session.sessionId === data.session.sessionId) {
      return driver?.displayName;
    }

    const name = sessionLabel(sessionTypeName(sim, session.sessionType), session);
    return driver === null || driversOf(session).length < 2
      ? name
      : `${name}, ${driver.displayName}`;
  };
  const isChoice = ({ session, driver }: OtherDriver) =>
    session.sessionId !== other?.session.sessionId || driver.entryNumber !== other.entryNumber;
  const here = comparable(data.session).filter(
    (one) => one.driver.entryNumber !== data.entryNumber && isChoice(one),
  );
  const elsewhere = otherSessions?.filter(isChoice);

  return (
    <div className="lap-picker">
      <label>
        <span className="lap-picker__line" />
        <span className="visually-hidden">Lap</span>
        <select value={lap?.number} onChange={(event) => props.onLap(Number(event.target.value))}>
          <Laps laps={laps} name={props.lapName} />
        </select>
      </label>
      <span>against</span>
      <label>
        <span className="lap-picker__line lap-picker__line--reference" />
        <span className="visually-hidden">Reference</span>
        <select
          value={reference === null ? '' : String(reference.number)}
          onChange={(event) => {
            const { value } = event.target;
            if (Number(value) > 0 || value === '0') {
              props.onReference(Number(value));
            } else {
              props.onOther(value === OWN ? null : value);
            }
          }}
        >
          {reference === null && (
            <option value="" disabled>
              None
            </option>
          )}
          {(!fromOther || other !== null) && (
            <optgroup label={other === null ? own : label(other)}>
              <Laps
                laps={referenceLaps}
                without={fromOther ? null : (lap?.number ?? null)}
                name={props.referenceLapName}
              />
            </optgroup>
          )}
          {(fromOther || here.length > 0) && (
            <optgroup label={isAlone ? 'Fastest lap of' : 'Fastest lap in this session of'}>
              {fromOther && <option value={OWN}>{own}</option>}
              <Others others={here} label={label} />
            </optgroup>
          )}
          {elsewhere?.length !== 0 && (
            <optgroup label="Fastest lap in other sessions">
              {elsewhere === undefined ? (
                <option disabled>Could not be loaded</option>
              ) : (
                <Others others={elsewhere} label={label} />
              )}
            </optgroup>
          )}
        </select>
      </label>
      {total !== null && (
        <span className="lap-picker__total">
          <b className={tone(total)}>{formatSigned(total, 3)}</b>
          {sampled !== null && ` (${formatSigned(sampled, 3)} by the samples)`}
        </span>
      )}
      {props.children}
    </div>
  );
}

function Others({
  others,
  label,
}: {
  others: readonly OtherDriver[];
  label: (other: OtherDriver) => string | undefined;
}) {
  return others.map((other) => (
    <option key={other.id} value={other.id}>
      {label(other)}, {formatLapTime(other.bestLapMs)}
    </option>
  ));
}

interface LapsProps {
  laps: readonly LapEntry[];
  name: (lap: LapEntry) => string;
  /** The lap it is compared with, which would only be compared with itself. */
  without?: number | null;
}

function Laps({ laps, name, without = null }: LapsProps) {
  const fastest = fastestLap(laps);

  return laps
    .filter((lap) => lap.recorded && lap.number !== without)
    .map((lap) => (
      <option key={lap.number} value={lap.number}>
        {name(lap)}, {lap.timeMs === null ? 'no time' : formatLapTime(lap.timeMs)}
        {lap === fastest ? ', fastest' : lap.valid || lap.timeMs === null ? '' : ', not valid'}
      </option>
    ));
}
