import { memo, useCallback, type CSSProperties } from 'react';
import { formatLapTime, formatSigned } from '../format/format';
import type { LoadedLaps } from './LapLoader';
import { fastestLap, type LapEntry, type Part } from './comparison';
import { drawStrip } from './drawTrace';
import { timeLost } from './lapTrace';
import type { LapTrace } from './simLaps';
import type { Track } from './track';
import { colours, useCanvas } from './useCanvas';

interface LapTableProps {
  laps: readonly LapEntry[];
  selected: number | null;
  /** The reference, when it is a lap of this session. */
  reference: number | null;
  referenceName: string | null;
  referenceTrace: LapTrace | null;
  loaded: LoadedLaps['traces'];
  refused: LoadedLaps['refused'];
  onSelect: (lap: number) => void;
}

/** Every lap of the session, and where each lost and won time against the reference. */
export function LapTable({
  track,
  part,
  ...table
}: LapTableProps & { track: Track; part: Part | null }) {
  const place = part?.map((position) => `${(position / track.end) * 100}%`);

  return (
    <div className="lap-list">
      <Rows {...table} />
      {place !== undefined && table.referenceTrace !== null && (
        <div
          className="lap-list__part"
          style={{ '--from': place[0], '--to': place[1] } as CSSProperties}
        >
          <div />
        </div>
      )}
    </div>
  );
}

const Rows = memo(function Rows(props: LapTableProps) {
  const { laps, selected, reference, referenceName, onSelect } = props;
  const fastest = fastestLap(laps);

  return (
    <table className="lap-list__table">
      <caption className="visually-hidden">Laps</caption>
      <thead>
        <tr>
          <th scope="col">Lap</th>
          <th scope="col">Time</th>
          <th scope="col" className="lap-list__gap">
            To fastest
          </th>
          <th scope="col" className="lap-list__strip">
            {referenceName === null ? (
              <span className="visually-hidden">Against the reference</span>
            ) : (
              `Against ${reference === null ? referenceName : `lap ${reference}`}`
            )}
          </th>
        </tr>
      </thead>
      <tbody>
        {laps.map((lap) => (
          <tr
            key={lap.number}
            data-selected={lap.number === selected}
            data-invalid={!lap.valid}
            onClick={lap.recorded ? () => onSelect(lap.number) : undefined}
          >
            <th scope="row">{lap.number}</th>
            <td>
              <button
                type="button"
                aria-pressed={lap.number === selected}
                aria-label={`Lap ${lap.number}, ${time(lap)}${lap === fastest ? ', fastest' : ''}`}
                className={lap === fastest ? 'best' : undefined}
                disabled={!lap.recorded}
              >
                {time(lap)}
              </button>
            </td>
            <td className="lap-list__gap">{toFastest(lap, fastest)}</td>
            <td className="lap-list__strip">
              {lap.number === reference ? 'Reference' : <Against lap={lap} {...props} />}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
});

const time = (lap: LapEntry): string =>
  lap.timeMs === null ? 'No time' : formatLapTime(lap.timeMs);

function toFastest(lap: LapEntry, fastest: LapEntry | null): string {
  if (lap === fastest) {
    return 'Fastest';
  }

  if (!lap.valid) {
    return lap.timeMs === null ? '' : 'Not valid';
  }

  return lap.timeMs === null || fastest === null
    ? ''
    : formatSigned((lap.timeMs - fastest.timeMs!) / 1000, 3);
}

function Against({ lap, loaded, refused, referenceTrace }: { lap: LapEntry } & LapTableProps) {
  const trace = loaded.get(lap.number);
  if (!lap.recorded) {
    return 'No telemetry';
  }

  if (refused.has(lap.number) || trace === null) {
    return 'Cannot be compared';
  }

  return (
    trace !== undefined &&
    referenceTrace !== null && <Strip lap={trace} reference={referenceTrace} />
  );
}

const Strip = memo(function Strip({ lap, reference }: { lap: LapTrace; reference: LapTrace }) {
  const canvas = useCanvas(
    useCallback(
      (g, width, height) =>
        drawStrip(g, width, height, colours(g.canvas), timeLost(lap, reference)),
      [lap, reference],
    ),
  );

  return <canvas ref={canvas} aria-hidden="true" />;
});
