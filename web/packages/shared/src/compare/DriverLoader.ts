import { firstWithTrace, LapLoader, type Extent, type LoadedLaps, type Wanted } from './LapLoader';
import type { TraceReader } from './simLaps';
import { goesOn, type StoredSessionData } from './storedSession';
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
  const isOver = !goesOn(parts);
  const loaders = parts.map(({ recording, sampledLapNumbers }) => ({
    loader: new LapLoader(recording.recordingId, sampledLapNumbers, sim, track, extent, isOver),
    has: (lap: number) => recordingOf.get(lap) === recording,
  }));

  return loaders.length > 1 ? new DriverLoader(loaders, isOver) : (loaders[0]?.loader ?? null);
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
  private snapshot: LoadedLaps;

  constructor(
    private readonly parts: readonly Part[],
    private readonly isOver: boolean,
  ) {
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
        firstOf: wanted.firstOf && (first !== undefined && has(first) ? [first] : []),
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

  /**
   * Not after a failure, because that would ask for everything again. While a recording goes on that is only whatever was
   * asked for before the lap that has no trace, and not when all laps are loaded anyway.
   */
  private canAskAgain(): boolean {
    return this.isOver
      ? !this.snapshot.failed
      : this.first !== undefined && this.wanted.others === undefined;
  }

  private readonly onChange = (): void => {
    this.snapshot = this.together();
    // It turned out to have none, and the next one can be in another recording.
    if (this.first !== this.findFirst() && this.canAskAgain()) {
      this.want(this.wanted);
    }
    this.listeners.forEach((listener) => listener());
  };

  private together(): LoadedLaps {
    const loaded = this.parts.map(({ loader, has }) => ({ ...loader.current(), has }));

    return {
      traces: new Map(loaded.flatMap(({ traces, has }) => [...traces].filter(([lap]) => has(lap)))),
      timings: new Map(
        loaded.flatMap(({ timings, has }) => [...timings].filter(([lap]) => has(lap))),
      ),
      refused: new Map(
        loaded.flatMap(({ refused, has }) => [...refused].filter(([lap]) => has(lap))),
      ),
      failed: loaded.some(({ failed }) => failed),
    };
  }
}
