import { fetchLapsTelemetry, ReadApiError } from '../history/client';
import type { StoredLapSamples } from '../history/contracts';
import { lapEdges, lapTiming, lapTrace } from './lapTrace';
import type { LapTiming, LapTrace, TraceReader } from './simLaps';
import type { Track } from './track';

/** What the read service accepts in one request. */
const LAPS_PER_REQUEST = 8;

/**
 * With all their channels. That is half a megabyte, so a bad line loses little of it when it is cut, and a lap comes
 * together with those beside it.
 */
const WHOLE_LAPS_PER_REQUEST = 3;

/**
 * What a request is for: the laps that somebody chose, the rest of what is on screen, or what may be chosen next.
 * Nothing is asked for while something that comes before it is on its way.
 */
type Purpose = 0 | 1 | 2;
const CHOSEN = 0;
const SCREEN = 1;
const LATER = 2;

/**
 * Whether to load the laps beside a lap too. Without them its values can be read, but it cannot be
 * timed.
 */
export type Extent = 'timed' | 'untimed';

export interface Wanted {
  /** With all their values. */
  readonly laps: readonly number[];
  /** The first of these that has a trace, too. */
  readonly firstOf?: readonly number[] | undefined;
  /**
   * Every other lap as well. These are the channels that it takes to time one, which are loaded first. The values
   * come later, for when a lap is chosen.
   */
  readonly others?: readonly string[] | undefined;
}

export interface LoadedLaps {
  /** Null for a lap that has samples but no positions. */
  readonly traces: ReadonlyMap<number, LapTrace | null>;
  /** The same laps and those that only their timing is known of yet. */
  readonly timings: ReadonlyMap<number, LapTiming | null>;
  /** Laps the read service refused, and why. */
  readonly refused: ReadonlyMap<number, string>;
  /** Something on screen could not be loaded. Nothing more is loaded until someone asks again. */
  readonly failed: boolean;
}

export const NOTHING_LOADED: LoadedLaps = {
  traces: new Map(),
  timings: new Map(),
  refused: new Map(),
  failed: false,
};

/** The first of these that has a trace, as far as is known now. */
export const firstWithTrace = (
  laps: readonly number[],
  { traces, timings, refused }: Pick<LoadedLaps, 'traces' | 'timings' | 'refused'>,
): number | undefined =>
  laps.find((lap) => !refused.has(lap) && traces.get(lap) !== null && timings.get(lap) !== null);

/** What the read service sent of a lap. */
interface ReadLap {
  /** With every channel, and not only those for its timing. */
  readonly isWhole: boolean;
  /** Null when there is nothing more to make of them. */
  samples: StoredLapSamples | null;
  readonly edges: ReturnType<typeof lapEdges>;
}

interface Request {
  readonly laps: readonly number[];
  readonly isWhole: boolean;
  readonly channels: readonly string[];
  readonly purpose: Purpose;
  /** What {@link LapLoader.most} was. */
  readonly most: number;
  readonly controller: AbortController;
}

/**
 * Loads the laps of one recording: the ones that were chosen, then the timing of the others, then their values.
 *
 * A lap is only ready when the laps before and after it have been read too, because the car crosses
 * the line between two of them.
 *
 * While the recording goes on, its last lap can grow between one request and the next. Then the laps are asked for with
 * all their channels, as many as possible at once and one request after the other: those that were chosen, those beside
 * them, and the rest. So what is shown of a lap is of one moment, and of the latest that it can be. A recording that has
 * ended does not grow: the collector sends its end after the last of its samples.
 */
export class LapLoader {
  private readonly laps: readonly number[];
  private readonly recorded: ReadonlySet<number>;
  private readonly read = new Map<number, ReadLap>();
  /** Laps from a refused request. One of them is to blame, so each is asked for alone. */
  private readonly alone = new Set<number>();
  /**
   * Laps to ask for with all their channels at once, because it went wrong in parts: they had more samples than when they
   * were timed, or the answer about a part was an error. Only what is said about all of a lap counts.
   */
  private readonly inOnePiece = new Set<number>();
  private readonly listeners = new Set<() => void>();
  private wanted: Wanted = { laps: [] };
  private readonly requests = new Set<Request>();
  /** The most laps to ask for at once. Small after the line was cut, and then one request at a time. */
  private most = LAPS_PER_REQUEST;
  /** What nobody waits for could not be loaded, so it is left until something else is wanted. */
  private isLaterOff = false;
  /** Never changed, only replaced, and each map in it only when it has something new. React goes by that. */
  private loaded: LoadedLaps = NOTHING_LOADED;

  constructor(
    private readonly recordingId: string,
    recorded: readonly number[],
    private readonly sim: TraceReader,
    private readonly track: Track,
    private readonly extent: Extent,
    /** Whether the recording has ended, and the driver has none that goes on. */
    private readonly isOver: boolean,
  ) {
    this.laps = recorded;
    this.recorded = new Set(recorded);
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  readonly current = (): LoadedLaps => this.loaded;

  /** Loads these before any others. */
  want(wanted: Wanted): void {
    this.wanted = wanted;
    this.isLaterOff = false;
    for (const request of this.requests) {
      if (this.isInTheWay(request)) {
        this.drop(request);
      }
    }

    if (this.loaded.failed) {
      this.loaded = { ...this.loaded, failed: false };
      this.tell();
    }

    this.start();
  }

  stop(): void {
    this.requests.forEach((request) => this.drop(request));
  }

  /** Whether nobody waits for these laps any more, and they slow down those that are wanted now. */
  private isInTheWay({ laps, isWhole }: Request): boolean {
    if (!this.isOver) {
      const { laps: chosen, firstOf, others } = this.wanted;
      return (
        firstOf === undefined && others === undefined && !laps.some((lap) => chosen.includes(lap))
      );
    }

    const missing = this.awaited();
    return isWhole && missing.length > 0 && !laps.some((lap) => missing.includes(lap));
  }

  private drop(request: Request): void {
    request.controller.abort();
    this.requests.delete(request);
  }

  private chosen(): readonly number[] {
    return this.withBeside(this.wanted.laps);
  }

  private first(): readonly number[] {
    const first = firstWithTrace(this.wanted.firstOf ?? [], this.loaded);
    const untimed = [...this.inOnePiece].filter((lap) => !this.read.has(lap));
    return [...(first === undefined ? [] : this.withBeside([first])), ...untimed];
  }

  /** The whole laps that somebody waits for now. */
  private awaited(): readonly number[] {
    return [...this.chosen(), ...this.first()].filter((lap) => this.isMissing(lap, true));
  }

  private withBeside(laps: readonly number[]): readonly number[] {
    return this.extent === 'untimed' ? laps : laps.flatMap((lap) => [lap, lap - 1, lap + 1]);
  }

  private isMissing(lap: number, whole: boolean): boolean {
    const read = this.read.get(lap);

    return (
      this.recorded.has(lap) &&
      !this.loaded.refused.has(lap) &&
      (whole ? !read?.isWhole : read === undefined)
    );
  }

  private start(): void {
    for (let request = this.next(); request !== null; request = this.next()) {
      this.requests.add(request);
      void this.run(request);
    }
  }

  private next(): Request | null {
    if (this.loaded.failed) {
      return null;
    }

    const { others } = this.wanted;
    const all = others === undefined ? [] : this.laps;
    if (!this.isOver) {
      const { laps, firstOf } = this.wanted;
      const isOnlyFirst = firstOf !== undefined && others === undefined;
      const chosen = isOnlyFirst ? this.first() : [...laps, ...this.chosen()];
      return this.requests.size > 0 ? null : (this.ask(CHOSEN, chosen) ?? this.ask(LATER, all));
    }

    return (
      this.ask(CHOSEN, this.chosen()) ??
      this.ask(SCREEN, this.first()) ??
      this.ask(SCREEN, all, others) ??
      (this.isLaterOff ? null : this.ask(LATER, all))
    );
  }

  /** What to ask of these laps. Null when that is nothing, or not yet. With `timing` only those channels. */
  private ask(
    purpose: Purpose,
    laps: readonly number[],
    timing?: readonly string[],
  ): Request | null {
    const requests = [...this.requests];
    const isWhole = timing === undefined;
    const missing = [...new Set(laps)].filter(
      (lap) =>
        this.isMissing(lap, isWhole) && !requests.some((request) => request.laps.includes(lap)),
    );
    // A second request uses the time that the first is waiting. It is not worth it for what nobody waits for.
    const atOnce = purpose === LATER ? 1 : 2;
    const isBusy =
      this.most < LAPS_PER_REQUEST
        ? requests.length > 0
        : requests.some((request) => request.purpose < purpose) ||
          requests.filter((request) => request.purpose === purpose).length >= atOnce;
    if (missing.length === 0 || isBusy) {
      return null;
    }

    const lap = missing.find((lap) => this.alone.has(lap)) ?? missing[0]!;
    // What is here of a lap is not asked for again.
    const channelsOf = (lap: number) => {
      const known = this.inOnePiece.has(lap) ? {} : (this.read.get(lap)?.samples?.channels ?? {});
      return timing ?? this.sim.channels.filter((name) => !(name in known));
    };
    const channels = channelsOf(lap);
    const same = missing.filter((other) => channelsOf(other).length === channels.length);
    const most = Math.min(
      this.most,
      isWhole && this.isOver ? WHOLE_LAPS_PER_REQUEST : LAPS_PER_REQUEST,
    );

    return {
      laps: this.alone.has(lap) ? [lap] : same.slice(0, most),
      isWhole,
      channels,
      purpose,
      most: this.most,
      controller: new AbortController(),
    };
  }

  private async run(request: Request): Promise<void> {
    const { laps, channels, purpose, controller } = request;
    const { signal } = controller;
    try {
      const answer = await fetchLapsTelemetry(
        this.recordingId,
        laps,
        channels,
        signal,
        purpose === LATER ? 'low' : 'auto',
      );
      if (signal.aborted) {
        return;
      }

      this.accept(request, answer.laps);
      this.most = Math.min(LAPS_PER_REQUEST, this.most * 2);
    } catch (cause) {
      if (signal.aborted) {
        return;
      }

      this.refuse(request, cause);
    }

    this.requests.delete(request);
    this.build();
    this.tell();
    this.start();
  }

  private refuse({ laps, isWhole, channels, most }: Request, cause: unknown): void {
    const isAnswer = cause instanceof ReadApiError;
    // 408 is that it took too long. While a recording goes on that is a refusal too, as it always was.
    const isPassing = isAnswer && (cause.status === 429 || (this.isOver && cause.status === 408));
    const isRefusal = isAnswer && cause.status < 500 && !isPassing;
    if (isRefusal && laps.length > 1) {
      laps.forEach((lap) => this.alone.add(lap));
      return;
    }

    if (isAnswer && this.isPart(channels)) {
      laps.forEach((lap) => this.inOnePiece.add(lap));
      return;
    }

    if (isRefusal) {
      this.refuseLap(laps[0]!, cause.message);
      return;
    }

    if (!this.isOver) {
      this.loaded = { ...this.loaded, failed: true };
      return;
    }

    const isTooLate = cause instanceof DOMException && cause.name === 'TimeoutError';
    if (!isAnswer) {
      this.most = 1;
      // The line was cut. The next one may last long enough for a single lap.
      if (!isTooLate && most > 1) {
        return;
      }
    }

    // Something else can be wanted now than when it was asked for.
    const awaited = this.awaited();
    if (isWhole ? laps.some((lap) => awaited.includes(lap)) : this.wanted.others !== undefined) {
      this.loaded = { ...this.loaded, failed: true };
    } else {
      this.isLaterOff = true;
    }
  }

  private isPart(channels: readonly string[]): boolean {
    return this.isOver && channels.length < this.sim.channels.length;
  }

  private accept(
    { laps: asked, isWhole, channels }: Request,
    laps: readonly StoredLapSamples[],
  ): void {
    for (const lap of laps) {
      const known = this.read.get(lap.lapNumber)?.samples;
      if (known != null && known.sampleCount !== lap.sampleCount) {
        this.forget(lap.lapNumber);
        continue;
      }

      if (isWhole) {
        this.inOnePiece.delete(lap.lapNumber);
      }

      const samples = { ...lap, channels: { ...known?.channels, ...lap.channels } };
      this.read.set(lap.lapNumber, { isWhole, samples, edges: lapEdges(samples) });
    }

    // Asking again would never end.
    const answered = new Set(laps.map(({ lapNumber }) => lapNumber));
    for (const lap of asked.filter((lap) => !answered.has(lap))) {
      if (this.isPart(channels)) {
        this.inOnePiece.add(lap);
      } else {
        this.refuseLap(lap, 'The read service did not answer with this lap.');
      }
    }
  }

  /** What is here of the lap is old. Its times would be wrong, also when the new ones never come. */
  private forget(lap: number): void {
    this.inOnePiece.add(lap);
    this.read.delete(lap);
    // Those beside it were timed with it. None of the three has a trace yet, because that takes all of this one.
    const timings = new Map(this.loaded.timings);
    [lap - 1, lap, lap + 1].forEach((old) => timings.delete(old));
    this.loaded = { ...this.loaded, timings };
  }

  private refuseLap(lap: number, why: string): void {
    this.loaded = { ...this.loaded, refused: new Map([...this.loaded.refused, [lap, why]]) };
  }

  private build(): void {
    const untimed = this.extent === 'untimed';
    const traces = new Map(this.loaded.traces);
    const timings = new Map(this.loaded.timings);

    for (const [number, lap] of this.read) {
      const { samples, isWhole } = lap;
      if (samples === null) {
        continue;
      }

      // Also when they happen to be here, or its values would depend on what was looked at before.
      const before = untimed ? undefined : this.read.get(number - 1);
      const after = untimed ? undefined : this.read.get(number + 1);
      const settled = (whole: boolean) =>
        untimed || (!this.isMissing(number - 1, whole) && !this.isMissing(number + 1, whole));

      // At the line its values can be from a lap beside it, so the timing of that one is not enough.
      if (isWhole && settled(true)) {
        const trace = lapTrace(
          this.sim,
          this.track,
          samples,
          before?.isWhole === true ? before.edges.tail : undefined,
          after?.isWhole === true ? after.edges.head : undefined,
          untimed,
        );
        traces.set(number, trace);
        lap.samples = null;
        // The one that is on screen stays, or everything that is drawn with it would be drawn again.
        if (!untimed && !timings.has(number)) {
          timings.set(number, trace);
        }
      } else if (!untimed && settled(false) && !timings.has(number)) {
        timings.set(
          number,
          lapTiming(this.sim, this.track, samples, before?.edges.tail, after?.edges.head),
        );
      }
    }

    this.loaded = {
      ...this.loaded,
      ...(traces.size > this.loaded.traces.size && { traces }),
      ...(timings.size > this.loaded.timings.size && { timings }),
    };
  }

  private tell(): void {
    this.listeners.forEach((listener) => listener());
  }
}
