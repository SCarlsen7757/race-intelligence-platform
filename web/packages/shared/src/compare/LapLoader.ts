import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import type { StoredLapSamples } from '../history/contracts';
import { lapEdges, lapTrace } from './lapTrace';
import type { LapTrace, TraceReader } from './simLaps';
import type { Track } from './track';

/** What the read service accepts in one request. */
const LAPS_PER_REQUEST = 8;

/**
 * Which laps to load: every one, only those that are asked for, or those without the laps beside them,
 * which are enough to read their values but not to time them.
 */
export type Extent = 'every' | 'wanted' | 'untimed';

export interface LoadedLaps {
  /** Null for a lap that has samples but no positions. */
  readonly traces: ReadonlyMap<number, LapTrace | null>;
  /** Laps the read service refused, and why. */
  readonly refused: ReadonlyMap<number, string>;
  /** The service could not be reached. Nothing more is loaded until someone asks again. */
  readonly failed: boolean;
}

export const NOTHING_LOADED: LoadedLaps = { traces: new Map(), refused: new Map(), failed: false };

/**
 * Loads the laps of one recording: the ones on screen first, then the others.
 *
 * A lap is only ready when the laps before and after it have been read too, because the car crosses
 * the line between two of them.
 */
export class LapLoader {
  private readonly laps: readonly number[];
  private readonly recorded: ReadonlySet<number>;
  private readonly traces = new Map<number, LapTrace | null>();
  private readonly refused = new Map<number, string>();
  private readonly edges = new Map<number, ReturnType<typeof lapEdges>>();
  /** Read, but still waiting for a neighbour. */
  private readonly waiting = new Map<number, StoredLapSamples>();
  /** Laps from a refused request. One of them is to blame, so each is asked for alone. */
  private readonly alone = new Set<number>();
  private readonly listeners = new Set<() => void>();
  private wanted: readonly number[] = [];
  /** Instead of the wanted ones, the first of these that has a trace. */
  private candidates: readonly number[] | null = null;
  private request: AbortController | null = null;
  /** What the request is for. */
  private asked: readonly number[] = [];
  /** Whether nobody is waiting for that. */
  private isAhead = false;
  private snapshot: LoadedLaps = NOTHING_LOADED;

  constructor(
    private readonly recordingId: string,
    recorded: readonly number[],
    private readonly sim: TraceReader,
    private readonly track: Track,
    private readonly extent: Extent,
  ) {
    this.laps = recorded;
    this.recorded = new Set(recorded);
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  readonly current = (): LoadedLaps => this.snapshot;

  /** Loads these before any others. */
  want(laps: readonly number[]): void {
    this.wanted = laps;
    this.candidates = null;
    // Nobody looks at those any more, and they would be waited for.
    if (this.extent !== 'every' && !this.asked.some((lap) => laps.includes(lap))) {
      this.stop();
    }

    this.start();
  }

  /** Loads the first of these that has a trace, and no others until some are wanted. */
  wantFirstOf(laps: readonly number[]): void {
    this.candidates = laps;
    this.start();
  }

  private start(): void {
    if (this.request === null) {
      void this.run();
    }
  }

  stop(): void {
    this.request?.abort();
    this.request = null;
  }

  private next(): readonly number[] {
    const missing = (lap: number) =>
      this.recorded.has(lap) && !this.edges.has(lap) && !this.refused.has(lap);
    const candidate = this.candidates?.find(
      (lap) => !this.refused.has(lap) && this.traces.get(lap) !== null,
    );
    const wanted =
      this.candidates === null ? this.wanted : candidate === undefined ? [] : [candidate];
    const beside = this.extent === 'untimed' ? [] : wanted.flatMap((lap) => [lap - 1, lap + 1]);
    const first = [...new Set([...wanted, ...beside])].filter(missing);
    const everything = this.extent === 'every' && this.candidates === null;
    const queue = first.length > 0 || !everything ? first : this.laps.filter(missing);
    const alone = queue.find((lap) => this.alone.has(lap));
    this.isAhead = first.length === 0;

    return alone === undefined ? queue.slice(0, LAPS_PER_REQUEST) : [alone];
  }

  private async run(): Promise<void> {
    const request = new AbortController();
    this.request = request;
    if (this.snapshot.failed) {
      this.publish(false);
    }

    for (let laps = this.next(); laps.length > 0; laps = this.next()) {
      let failed = false;
      this.asked = laps;
      try {
        const answer = await fetchLapsTelemetry(
          this.recordingId,
          laps,
          this.sim.channels,
          request.signal,
          this.isAhead ? 'low' : 'auto',
        );
        if (request.signal.aborted) {
          return;
        }

        this.accept(laps, answer.laps);
      } catch (cause) {
        if (request.signal.aborted) {
          return;
        }

        if (!(cause instanceof ReadApiError) || cause.status >= 500 || cause.status === 429) {
          failed = true;
        } else if (laps.length > 1) {
          laps.forEach((lap) => this.alone.add(lap));
          continue;
        } else {
          this.refused.set(laps[0]!, cause.message);
        }
      }

      this.build();
      this.publish(failed);
      if (failed) {
        break;
      }
    }

    this.request = null;
  }

  private accept(asked: readonly number[], laps: readonly StoredLapSamples[]): void {
    for (const lap of laps) {
      this.edges.set(lap.lapNumber, lapEdges(lap));
      this.waiting.set(lap.lapNumber, lap);
    }

    // Asking again would never end.
    for (const lap of asked) {
      if (!this.edges.has(lap)) {
        this.refused.set(lap, 'The read service did not answer with this lap.');
      }
    }
  }

  private build(): void {
    const untimed = this.extent === 'untimed';
    const settled = (lap: number) =>
      untimed || !this.recorded.has(lap) || this.edges.has(lap) || this.refused.has(lap);

    for (const [number, lap] of this.waiting) {
      if (settled(number - 1) && settled(number + 1)) {
        // Also when they happen to be here, or its values would depend on what was looked at before.
        const before = untimed ? undefined : this.edges.get(number - 1)?.tail;
        const after = untimed ? undefined : this.edges.get(number + 1)?.head;
        this.traces.set(number, lapTrace(this.sim, this.track, lap, before, after, untimed));
        this.waiting.delete(number);
      }
    }
  }

  private publish(failed: boolean): void {
    this.snapshot = {
      traces: new Map(this.traces),
      refused: new Map(this.refused),
      failed,
    };
    this.listeners.forEach((listener) => listener());
  }
}
