import { useMemo, useSyncExternalStore } from 'react';
import type { Part } from '../compare/comparison';
import { ChannelRow, DeltaRow } from '../compare/TraceRows';
import type { TraceRow } from '../compare/simLaps';
import type { ChartProps } from '../layout/catalogue';
import type { ChartPart } from '../layout/parts';
import { formatLapTime } from '../format/format';
import { useSim } from '../sim/sim';
import type { RunningLap } from './runningLap';
import { useRaceSession } from './session';

const DELTA_HEIGHT = 92;

/** A row of the lap in progress. Without a name it is the time lost. */
type LapRow = TraceRow | 'delta';

const DELTA: ChartPart = {
  id: 'delta',
  name: 'Time lost',
  about: 'How far the lap is behind the best one.',
};

/** One part for each row. */
export const traceParts = (rows: readonly TraceRow[]): readonly ChartPart[] =>
  rows.map(({ key, name, about }) => ({ id: key, name, about }));

export const lapRowParts = (rows: readonly TraceRow[]): readonly ChartPart[] => [
  DELTA,
  ...traceParts(rows),
];

/** The lap in progress, with these rows. They line up with those in other panes of the same width. */
export function LiveLap({ show }: ChartProps) {
  const { rows } = useSim().laps;
  const { runningLap } = useRaceSession();
  const chosen = show.flatMap((id): readonly LapRow[] =>
    id === DELTA.id ? ['delta'] : rows.filter(({ key }) => key === id),
  );

  return runningLap !== null && <Rows rows={chosen} runningLap={runningLap} />;
}

/** The lap in progress against the best one, on the same rows as when laps are compared. */
function Rows({ rows, runningLap }: { rows: readonly LapRow[]; runningLap: RunningLap }) {
  const { track, subscribe, get } = runningLap;
  const shown = useSyncExternalStore(subscribe, get, get);
  const view = useMemo((): Part => [0, track.end], [track]);

  if (shown === null) {
    return <p className="race__state">No lap yet</p>;
  }

  const { number, lap, at, best, reference, delta } = shown;
  if (delta === null && rows.every((row) => row === 'delta')) {
    return <p className="race__state">No lap to compare with yet</p>;
  }

  return (
    <div className="live-lap">
      <h2>
        <span className="lap-picker__line" />
        Lap {number}
        {best !== null && (
          <>
            <span className="lap-picker__line lap-picker__line--reference" />
            Lap {best.recorded.lap.lapNumber}, {formatLapTime(best.timeMs)}
          </>
        )}
      </h2>
      <div className="traces">
        <div className="traces__rows">
          {rows.map((row) =>
            row !== 'delta' ? (
              <ChannelRow
                key={row.key}
                row={row}
                lap={lap}
                reference={reference}
                at={at}
                view={view}
                height={row.raceHeight ?? row.height}
              />
            ) : (
              delta !== null && (
                <DeltaRow key="delta" delta={delta} at={at} view={view} height={DELTA_HEIGHT} />
              )
            ),
          )}
          <div className="live-lap__place" aria-hidden="true">
            <div className="traces__cursor" style={{ left: `${(at / track.end) * 100}%` }} />
          </div>
        </div>
      </div>
    </div>
  );
}
