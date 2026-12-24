import { LapLoader, type Extent, type LoadedLaps } from './LapLoader';
import type { TraceReader } from './simLaps';
import type { StoredSessionData } from './storedSession';
import type { Track } from './track';

/** Loads laps, whether they are in one recording or in several. */
export type LapSource = Pick<LapLoader, 'want' | 'wantFirstOf' | 'stop' | 'subscribe' | 'current'>;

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
  private candidates: readonly number[] | null = null;
  /** The one of them that is being loaded. */
  private candidate: number | undefined;
  private snapshot: LoadedLaps;

  constructor(private readonly parts: readonly Part[]) {
    this.snapshot = this.together();
    parts.forEach(({ loader }) => loader.subscribe(this.onChange));
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  readonly current = (): LoadedLaps => this.snapshot;

  want(laps: readonly number[]): void {
    this.candidates = null;
    this.parts.forEach(({ loader, has }) => loader.want(laps.filter(has)));
  }

  wantFirstOf(laps: readonly number[]): void {
    this.candidates = laps;
    this.tryCandidate();
  }

  stop(): void {
    this.parts.forEach(({ loader }) => loader.stop());
  }

  private tryCandidate(): void {
    const { traces, refused } = this.snapshot;
    this.candidate = this.candidates?.find((lap) => !refused.has(lap) && traces.get(lap) !== null);
    const { candidate } = this;
    this.parts.forEach(({ loader, has }) =>
      loader.wantFirstOf(candidate !== undefined && has(candidate) ? [candidate] : []),
    );
  }

  private readonly onChange = (): void => {
    this.snapshot = this.together();
    const { traces, refused } = this.snapshot;
    if (
      this.candidates !== null &&
      this.candidate !== undefined &&
      (refused.has(this.candidate) || traces.get(this.candidate) === null)
    ) {
      this.tryCandidate();
    }
    this.listeners.forEach((listener) => listener());
  };

  private together(): LoadedLaps {
    const loaded = this.parts.map(({ loader, has }) => ({ ...loader.current(), has }));

    return {
      traces: new Map(loaded.flatMap(({ traces, has }) => [...traces].filter(([lap]) => has(lap)))),
      refused: new Map(
        loaded.flatMap(({ refused, has }) => [...refused].filter(([lap]) => has(lap))),
      ),
      failed: loaded.some(({ failed }) => failed),
    };
  }
}
