import { useEffect, useMemo, useState } from 'react';
import { lapTrace, timeLost } from '../compare/lapTrace';
import type { LapTrace, RecordedLaps, SimLaps } from '../compare/simLaps';
import { ChannelRow, DeltaRow } from '../compare/TraceRows';
import { createTrack, type Track } from '../compare/track';
import type { Part } from '../compare/comparison';
import { formatLapTime } from '../format/format';
import type { LiveStore } from '../live/store';
import { useLive } from '../live/useLive';
import { useSim } from '../sim/sim';

const EVERY_MS = 100;
const DELTA_HEIGHT = 92;

interface Shown {
  readonly number: number;
  readonly lap: LapTrace;
  readonly best: RecordedLaps['best'];
}

/** The lap in progress, ten times a second. The samples come faster, and React never hears of them. */
function useRunningLap(store: LiveStore, driverKey: string, sim: SimLaps, track: Track) {
  const [shown, setShown] = useState<Shown | null>(null);

  useEffect(() => {
    let seen = -1;
    const timer = setInterval(() => {
      const laps = store.lapsFor(driverKey);
      if (laps === null || laps.version === seen) {
        return;
      }

      seen = laps.version;
      const { running, best } = laps;
      const lap =
        running === null ? null : lapTrace(sim, track, running.lap, running.before, running.after);
      setShown(
        lap === null || running === null ? null : { number: running.lap.lapNumber, lap, best },
      );
    }, EVERY_MS);

    return () => clearInterval(timer);
  }, [store, driverKey, sim, track]);

  return shown;
}

/** The furthest place the lap has come to. */
function latest(lap: LapTrace): number {
  let at = lap.elapsed.length - 1;
  while (at > 0 && Number.isNaN(lap.elapsed[at]!)) {
    at--;
  }

  return at;
}

/** The lap in progress against the best one, on the same rows as when laps are compared. */
export function LiveLap({
  driverKey,
  lengthMeters,
}: {
  driverKey: string;
  lengthMeters: number | undefined;
}) {
  const { store } = useLive();
  const sim = useSim().laps;
  const track = useMemo(() => createTrack(lengthMeters), [lengthMeters]);
  const view = useMemo((): Part => [0, track.end], [track]);
  const shown = useRunningLap(store, driverKey, sim, track);
  const recorded = shown?.best?.recorded ?? null;
  const reference = useMemo(
    () =>
      recorded === null
        ? null
        : lapTrace(sim, track, recorded.lap, recorded.before, recorded.after),
    [sim, track, recorded],
  );
  const lap = shown?.lap ?? null;
  const delta = useMemo(
    () => (lap === null || reference === null || !lap.started ? null : timeLost(lap, reference)),
    [lap, reference],
  );

  if (shown === null) {
    return null;
  }

  const at = latest(shown.lap);

  return (
    <section className="live-lap">
      <h2>
        <span className="lap-picker__line" />
        Lap {shown.number}
        {recorded !== null && (
          <>
            <span className="lap-picker__line lap-picker__line--reference" />
            Lap {recorded.lap.lapNumber}, {formatLapTime(shown.best!.timeMs)}
          </>
        )}
      </h2>
      <div className="traces">
        <div className="traces__rows">
          {delta !== null && <DeltaRow delta={delta} at={at} view={view} height={DELTA_HEIGHT} />}
          {sim.rows.map(
            (row) =>
              row.raceHeight !== undefined && (
                <ChannelRow
                  key={row.key}
                  row={row}
                  lap={shown.lap}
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
    </section>
  );
}
