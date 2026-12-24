import { lapTrace, timeLost } from '../compare/lapTrace';
import type { LapTrace, RecordedLap, RecordedLaps, SimLaps } from '../compare/simLaps';
import type { Track } from '../compare/track';
import type { LiveStore } from '../live/store';
import { recent, type Recent } from './recent';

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
  /** The lap before this one, whether it counts or not. */
  readonly previous: { readonly number: number; readonly lap: LapTrace } | null;
}

/** For `useSyncExternalStore`. */
export interface RunningLap {
  readonly track: Track;
  readonly subscribe: (listener: () => void) => () => void;
  readonly get: () => RunningLapView | null;
  /** The last seconds, as new as they can be. For what is drawn without React. */
  readonly recent: () => Recent | null;
  /** Changes with every sample. */
  readonly version: () => number;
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
  let last: { readonly version: number; readonly recent: Recent | null } | null = null;

  /** Finished laps do not change, so each is read once. */
  const traces = new WeakMap<RecordedLap, { readonly trace: LapTrace | null }>();
  const traceOf = (recorded: RecordedLap): LapTrace | null => {
    const { lap, before, after } = recorded;
    const known = traces.get(recorded) ?? { trace: lapTrace(sim, track, lap, before, after) };
    traces.set(recorded, known);

    return known.trace;
  };

  const read = () => {
    const laps = store.lapsFor(driverKey);
    if (laps === null || laps.version === seen) {
      return;
    }

    seen = laps.version;
    const { running, best } = laps;
    const reference = best === null ? null : traceOf(best.recorded);
    const before = laps.completed[0];
    const beforeTrace = before === undefined ? null : traceOf(before);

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
            previous:
              before === undefined || beforeTrace === null
                ? null
                : { number: before.lap.lapNumber, lap: beforeTrace },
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
    version: () => store.lapsFor(driverKey)?.version ?? 0,
    recent() {
      const laps = store.lapsFor(driverKey);
      if (laps === null) {
        return null;
      }

      // Several rows ask for the same one.
      if (last?.version !== laps.version) {
        last = { version: laps.version, recent: recent(sim, track, laps, traceOf) };
      }

      return last.recent;
    },
  };
}
