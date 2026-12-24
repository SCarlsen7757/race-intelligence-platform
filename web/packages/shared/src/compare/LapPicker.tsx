import type { ReactNode } from 'react';
import { formatLapTime, formatSigned } from '../format/format';
import type { StoredRecording } from '../history/contracts';
import { sessionTypeName, useSim } from '../sim/sim';
import { fastestLap, sessionLabel, type LapEntry } from './comparison';

interface LapPickerProps {
  laps: readonly LapEntry[];
  lap: LapEntry | null;
  onLap: (lap: number) => void;
  /** The laps of the session the reference is from. */
  referenceLaps: readonly LapEntry[];
  reference: LapEntry | null;
  /** What a lap is called, which tells whose session it is from. */
  lapName: (lap: LapEntry) => string;
  referenceLapName: (lap: LapEntry) => string;
  onReference: (lap: number) => void;
  /** The reference is from another session, also when that one could not be read. */
  fromOtherSession: boolean;
  /** That session, once it is loaded. */
  referenceSession: StoredRecording | null;
  /** Null when they could not be read. */
  otherSessions: readonly StoredRecording[] | null;
  onReferenceSession: (recordingId: string | null) => void;
  /** Seconds, by the simulator's own lap times. */
  total: number | null;
  /** Seconds by the samples, when they say something else. */
  sampled: number | null;
  /** Beside it. */
  children: ReactNode;
}

const THIS_SESSION = 'this';
const tone = (seconds: number) => (seconds > 0 ? 'lost' : 'won');

/** Which lap is compared with which, and the difference between them. */
export function LapPicker(props: LapPickerProps) {
  const { laps, lap, reference, referenceLaps, referenceSession, otherSessions } = props;
  const { fromOtherSession } = props;
  const { total, sampled } = props;
  const sim = useSim();
  const label = (session: StoredRecording) =>
    sessionLabel(sessionTypeName(sim, session.sessionType), session);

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
              props.onReferenceSession(value === THIS_SESSION ? null : value);
            }
          }}
        >
          {reference === null && (
            <option value="" disabled>
              None
            </option>
          )}
          {(!fromOtherSession || referenceSession !== null) && (
            <optgroup label={referenceSession === null ? 'This session' : label(referenceSession)}>
              <Laps
                laps={referenceLaps}
                without={fromOtherSession ? null : (lap?.number ?? null)}
                name={props.referenceLapName}
              />
            </optgroup>
          )}
          {(fromOtherSession || otherSessions === null || otherSessions.length > 0) && (
            <optgroup label="Fastest lap of">
              {fromOtherSession && <option value={THIS_SESSION}>This session</option>}
              {otherSessions === null && (
                <option disabled>Other sessions could not be loaded</option>
              )}
              {otherSessions
                ?.filter((session) => session.recordingId !== referenceSession?.recordingId)
                .map((session) => (
                  <option key={session.recordingId} value={session.recordingId}>
                    {label(session)}, {formatLapTime(session.bestLapMs)}
                  </option>
                ))}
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
