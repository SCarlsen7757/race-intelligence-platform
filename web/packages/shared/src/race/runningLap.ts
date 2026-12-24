import { lapTrace, timeLost } from '../compare/lapTrace';
import type { LapTrace, RecordedLap, RecordedLaps, SimLaps } from '../compare/simLaps';
import type { Track } from '../compare/track';
import type { LiveStore } from '../live/store';

const EVERY_MS = 100;

/** The lap in progress, up to now. */
export interface RunningLapView {
  readonly number: number;
  readonly lap: LapTrace;
  /** The furthest place it has come to. */
  readonly at: number;
  readonly best: RecordedLaps['best'];
  /** The best lap to compare with. Null until there is one. */
  readonly reference: LapTrace | null;
  /** Seconds behind it at each place. Null without a whole beginning of the lap. */
  readonly delta: Float64Array | null;
}

/** For `useSyncExternalStore`. */
export interface RunningLap {
  readonly track: Track;
  readonly subscribe: (listener: () => void) => () => void;
  readonly get: () => RunningLapView | null;
}

function latest(lap: LapTrace): number {
  let at = lap.elapsed.length - 1;
  while (at > 0 && Number.isNaN(lap.elapsed[at]!)) {
    at--;
  }

  return at;
}

/**
 * Follows the lap in progress of one driver, ten times a second. The samples come faster, and React
 * never hears of them.
 *
 * One for all the charts that show it. It does nothing while there are none.
 */
export function followRunningLap(
  store: LiveStore,
  driverKey: string,
  sim: SimLaps,
  track: Track,
): RunningLap {
  const listeners = new Set<() => void>();
  let timer: ReturnType<typeof setInterval> | undefined;
  let seen = -1;
  let view: RunningLapView | null = null;
  let recorded: RecordedLap | null = null;
  let reference: LapTrace | null = null;

  const read = () => {
    const laps = store.lapsFor(driverKey);
    if (laps === null || laps.version === seen) {
      return;
    }

    seen = laps.version;
    const { running, best } = laps;
    if ((best?.recorded ?? null) !== recorded) {
      recorded = best?.recorded ?? null;
      reference =
        recorded === null
          ? null
          : lapTrace(sim, track, recorded.lap, recorded.before, recorded.after);
    }

    const lap =
      running === null ? null : lapTrace(sim, track, running.lap, running.before, running.after);
    view =
      lap === null || running === null
        ? null
        : {
            number: running.lap.lapNumber,
            lap,
            at: latest(lap),
            best,
            reference,
            delta: reference === null || !lap.started ? null : timeLost(lap, reference),
          };
    listeners.forEach((listener) => listener());
  };

  return {
    track,
    subscribe(listener) {
      listeners.add(listener);
      timer ??= setInterval(read, EVERY_MS);

      return () => {
        listeners.delete(listener);
        if (listeners.size === 0) {
          clearInterval(timer);
          timer = undefined;
        }
      };
    },
    get: () => view,
  };
}
