import { useMemo, useSyncExternalStore } from 'react';
import type { Part } from '../compare/comparison';
import { ChannelRow, DeltaRow } from '../compare/TraceRows';
import type { TraceRow } from '../compare/simLaps';
import { formatLapTime } from '../format/format';
import { useSim } from '../sim/sim';
import type { RunningLap } from './runningLap';
import { useRaceSession } from './session';

const DELTA_HEIGHT = 92;

export function LiveLap() {
  const { rows } = useSim().laps;
  return <LiveRows delta rows={rows.filter((row) => row.raceHeight !== undefined)} />;
}

/** Some rows of the lap in progress. They line up with those in other panes of the same width. */
export function LiveRows(props: { delta?: boolean; rows: readonly TraceRow[] }) {
  const { runningLap } = useRaceSession();
  return runningLap !== null && <Rows {...props} runningLap={runningLap} />;
}

/** The lap in progress against the best one, on the same rows as when laps are compared. */
function Rows({
  delta: withDelta = false,
  rows,
  runningLap,
}: {
  delta?: boolean;
  rows: readonly TraceRow[];
  runningLap: RunningLap;
}) {
  const { track, subscribe, get } = runningLap;
  const shown = useSyncExternalStore(subscribe, get, get);
  const view = useMemo((): Part => [0, track.end], [track]);

  if (shown === null) {
    return <p className="race__state">No lap yet</p>;
  }

  const { number, lap, at, best, reference, delta } = shown;
  if (delta === null && rows.length === 0) {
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
          {withDelta && delta !== null && (
            <DeltaRow delta={delta} at={at} view={view} height={DELTA_HEIGHT} />
          )}
          {rows.map((row) => (
            <ChannelRow
              key={row.key}
              row={row}
              lap={lap}
              reference={reference}
              at={at}
              view={view}
              height={row.raceHeight ?? row.height}
            />
          ))}
          <div className="live-lap__place" aria-hidden="true">
            <div className="traces__cursor" style={{ left: `${(at / track.end) * 100}%` }} />
          </div>
        </div>
      </div>
    </div>
  );
}
