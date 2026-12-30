import {
  firstWithTrace,
  LapLoader,
  NOTHING_LOADED,
  type Extent,
  type LoadedLaps,
  type Wanted,
} from './LapLoader';
import type { TraceReader } from './simLaps';
import type { StoredSessionData } from './storedSession';
import type { Track } from './track';

/** Loads laps, whether they are in one recording or in several. */
export type LapSource = Pick<LapLoader, 'want' | 'stop' | 'subscribe' | 'current'>;

/** The laps of one driver in a session. */
export function loaderOf(
  { parts, recordingOf }: Pick<StoredSessionData, 'parts' | 'recordingOf'>,
  sim: TraceReader,
  track: Track,
  extent: Extent,
): LapSource | null {
  // Each reads the laps beside its own from its own recording, because the clock of the game begins
  // again in the next one.
  const loaders = parts.map(({ recording, sampledLapNumbers }) => ({
    loader: new LapLoader(recording.recordingId, sampledLapNumbers, sim, track, extent),
    has: (lap: number) => recordingOf.get(lap) === recording,
  }));

  return loaders.length > 1 ? new DriverLoader(loaders) : (loaders[0]?.loader ?? null);
}

interface Part {
  readonly loader: LapLoader;
  /** Whether the lap is taken from this one. */
  readonly has: (lap: number) => boolean;
}

/** The recordings of a driver who left and came back, as if they were one. */
class DriverLoader implements LapSource {
  private readonly listeners = new Set<() => void>();
  private wanted: Wanted = { laps: [] };
  /** The first lap that has a trace, of those where only that one is wanted. */
  private first: number | undefined;
  private loaded: readonly LoadedLaps[] = [];
  private snapshot: LoadedLaps = NOTHING_LOADED;

  constructor(private readonly parts: readonly Part[]) {
    this.snapshot = this.together();
    parts.forEach(({ loader }) => loader.subscribe(this.onChange));
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  readonly current = (): LoadedLaps => this.snapshot;

  want(wanted: Wanted): void {
    this.wanted = wanted;
    this.first = this.findFirst();
    const { first } = this;
    this.parts.forEach(({ loader, has }) =>
      loader.want({
        laps: wanted.laps.filter(has),
        firstOf: first !== undefined && has(first) ? [first] : [],
        others: wanted.others,
      }),
    );
  }

  stop(): void {
    this.parts.forEach(({ loader }) => loader.stop());
  }

  private findFirst(): number | undefined {
    return firstWithTrace(this.wanted.firstOf ?? [], this.snapshot);
  }

  private readonly onChange = (): void => {
    this.snapshot = this.together();
    // It turned out to have none, and the next one can be in another recording.
    if (this.first !== this.findFirst()) {
      this.want(this.wanted);
    }
    this.listeners.forEach((listener) => listener());
  };

  private together(): LoadedLaps {
    const before = this.loaded;
    const loaded = this.parts.map(({ loader }) => loader.current());
    this.loaded = loaded;
    /** The same map as before when nothing in it is new, as from one loader. */
    const join = <T>(
      known: ReadonlyMap<number, T>,
      of: (laps: LoadedLaps) => ReadonlyMap<number, T>,
    ): ReadonlyMap<number, T> =>
      before.length > 0 && loaded.every((laps, i) => of(laps) === of(before[i]!))
        ? known
        : new Map(
            loaded.flatMap((laps, i) => [...of(laps)].filter(([lap]) => this.parts[i]!.has(lap))),
          );

    return {
      traces: join(this.snapshot.traces, ({ traces }) => traces),
      timings: join(this.snapshot.timings, ({ timings }) => timings),
      refused: join(this.snapshot.refused, ({ refused }) => refused),
      failed: loaded.some(({ failed }) => failed),
    };
  }
}
