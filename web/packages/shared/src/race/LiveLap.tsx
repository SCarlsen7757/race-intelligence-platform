import { useMemo, useSyncExternalStore } from 'react';
import type { Part } from '../compare/comparison';
import { ChannelRow, DeltaRow } from '../compare/TraceRows';
import { formatLapTime } from '../format/format';
import { useSim } from '../sim/sim';
import type { RunningLap } from './runningLap';
import { useRaceSession } from './session';

const DELTA_HEIGHT = 92;

export function LiveLap() {
  const { runningLap } = useRaceSession();
  return runningLap !== null && <Rows runningLap={runningLap} />;
}

/** The lap in progress against the best one, on the same rows as when laps are compared. */
function Rows({ runningLap }: { runningLap: RunningLap }) {
  const { rows } = useSim().laps;
  const { track, subscribe, get } = runningLap;
  const shown = useSyncExternalStore(subscribe, get, get);
  const view = useMemo((): Part => [0, track.end], [track]);

  if (shown === null) {
    return null;
  }

  const { number, lap, at, best, reference, delta } = shown;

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
          {delta !== null && <DeltaRow delta={delta} at={at} view={view} height={DELTA_HEIGHT} />}
          {rows.map(
            (row) =>
              row.raceHeight !== undefined && (
                <ChannelRow
                  key={row.key}
                  row={row}
                  lap={lap}
                  reference={reference}
                  at={at}
                  view={view}
                  height={row.raceHeight}
                />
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
