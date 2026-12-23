import type {
  CarFrameMessage,
  LapHistoryMessage,
  LiveErrorMessage,
  LiveRoomSummary,
  LiveViewMessage,
  SessionStateMessage,
  TowerSnapshotMessage,
} from './contracts';
import type { RecordedLaps } from '../compare/simLaps';
import type { RaceClock } from '../race/lapsToGo';
import { RaceTracker, type RaceState } from '../race/RaceTracker';
import { TraceBuffer } from './traceBuffer';

/**
 * How much of the race the gap and position rings keep, and how far apart their samples are.
 *
 * A tower snapshot arrives about ten times a second and a race lasts hours, so a timeline needs
 * decimating far harder than a tyre chart does. One sample a second over two hours is 7,200 slots,
 * which is a few tens of kilobytes per driver and enough resolution to see an undercut land.
 */
export const RACE_TRACE_CAPACITY = 7200;
export const RACE_SAMPLE_INTERVAL_MS = 1000;

/** One driver's race, as the timeline widget reads it. */
export interface RaceTraces {
  /** Running position. Whole numbers, but a ring holds floats and a position is never absent. */
  position: TraceBuffer;
  /**
   * Seconds behind the leader.
   *
   * Derived rather than read: the wire carries only the gap to the car ahead, so the leader's own
   * gap is a running sum down the order. Computed once per snapshot here rather than once per
   * widget, because two widgets deriving it independently is two chances to derive it differently.
   */
  gapToLeaderSeconds: TraceBuffer;
}

/**
 * How many rows the room-wide lap feed keeps.
 *
 * A live activity log, not a reference record like `completedLaps`/`raceTraces` — trimming it loses
 * nothing a driver's own lap history table can't still answer. Sized like `EVENT_LOG_CAPACITY` for
 * the same reason: comfortably more than a session produces at once, and small enough to live in
 * React state.
 */
export const LAP_FEED_CAPACITY = 200;

/** One completed lap, as the room-wide feed reads it — every driver, in the order each was noticed. */
export interface LapFeedEntry {
  /** Distinct per entry, so React has a key that does not shift when the feed is trimmed. */
  id: number;
  driverKey: string;
  displayName: string;
  lapNumber: number;
  lapTimeMs: number | null;
  /** Cumulative splits, exactly as on the lap record — the last entry is the whole lap. */
  sectorMs: (number | null)[];
  valid?: boolean;
}

/**
 * What every simulator's dashboard shows: the rooms, the tower, the laps and the running order.
 *
 * **A followed car's telemetry is not here.** What a car reports is its simulator's business, so an
 * app extends this class and reads the frames in {@link applyCar}. This one only knows which cars
 * are followed and which of them have started streaming.
 *
 * **The 60 Hz rule.** Fast frames never reach React: a `setState` per frame is a full render sixty
 * times a second, and drops frames on a laptop long before it does on a desktop. An app keeps them
 * in plain fields and paints from `requestAnimationFrame`. Everything else changes ten times a
 * second at most and goes through React normally. {@link subscribe} is what React binds to, and it
 * is deliberately not called for fast frames.
 */
export class LiveStore {
  /**
   * The drivers the connection has actually subscribed to.
   *
   * Frames for anyone else are dropped. A frame for a driver just unfollowed can still be in flight
   * when the subscription changes, and admitting it would leave a car on screen that nobody asked
   * for — with rings that then never advance again.
   */
  private followedDriverKeys: ReadonlySet<string> = new Set();

  /**
   * The drivers currently holding a frame — the one thing about the focus stream React is told.
   *
   * Clicking "Show" subscribes and then sits on a panel full of em dashes until the first frame
   * lands. On a LAN that is twenty milliseconds and invisible; through a tunnel it is long enough
   * to click twice and wonder whether the first one registered.
   *
   * A set of keys rather than a count, and replaced rather than mutated, because it is written on
   * transitions only: gaining the first frame, losing the stream, dropping a subscription. That is
   * what keeps it inside the 60 Hz rule — one emit per subscription, not one per frame.
   */
  private focusReadyKeys: ReadonlySet<string> = new Set();

  private rooms: LiveRoomSummary[] = [];
  private tower: TowerSnapshotMessage | null = null;
  private sessionState: SessionStateMessage | null = null;

  private readonly raceTracker = new RaceTracker();
  private race: RaceState | null = null;
  /** With the moment it was right, on the clock of the timing. */
  private clock: (RaceClock & { readonly at: number }) | null = null;

  private lastError: LiveErrorMessage | null = null;
  private connected = false;

  // Keyed by driver so several expanded rows can be held at once. Replaced rather than mutated:
  // useSyncExternalStore compares snapshots by identity, and a mutated map would never look
  // changed.
  private lapHistories: Readonly<Record<string, LapHistoryMessage>> = {};

  /**
   * The race timeline, per driver, held outside React.
   *
   * The whole field, not only the followed car: a gap chart is about where everyone is, and
   * standings cover every driver in the session rather than only those running a collector. That is
   * also why this is keyed off tower snapshots rather than focus frames. The map deliberately grows
   * with every participant seen in the room: a driver disappearing from a later snapshot does not
   * discard their race rings, so their earlier race remains comparable until {@link resetFocus}.
   */
  private readonly raceTraces = new Map<string, RaceTraces>();

  /** When the race rings last sampled, so the decimation is by elapsed time not by snapshot count. */
  private lastRaceSampleAtMs = Number.NEGATIVE_INFINITY;

  /**
   * The room-wide lap feed — every driver's completed laps, in the order each was noticed.
   *
   * React state, for the same reason the event log is: it changes a few dozen times an hour and
   * feeds a scrolling list, not a paint loop.
   */
  private lapFeed: readonly LapFeedEntry[] = [];

  /** The highest lap number already fed per driver, so only a genuine increase is appended. */
  private readonly lastLapFeedLap = new Map<string, number>();

  private nextLapFeedId = 1;

  private readonly listeners = new Set<() => void>();

  /**
   * @param now Reads the clock the race rings are thinned against. Injected so a test can drive an
   * hour of racing through the store without waiting for one.
   */
  constructor(private readonly now: () => number = Date.now) {}

  /** Subscribes to everything React shows. Never fires for a fast frame. */
  subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
    };
  };

  // Snapshot getters are stable references so React's useSyncExternalStore does not loop: each
  // returns the same object until something actually replaces it.
  getRooms = (): LiveRoomSummary[] => this.rooms;
  getTower = (): TowerSnapshotMessage | null => this.tower;
  /** Who is where, worked out from the timing. */
  getRace = (): RaceState | null => this.race;

  /** The recorded laps of a car that is or was followed. Null in an app that records none. */
  lapsFor(_driverKey: string): RecordedLaps | null {
    return null;
  }

  /** What is left on the clock at the last timing update. It runs on when nobody reports it any more. */
  raceClock(): RaceClock | null {
    return this.clock === null || this.race === null
      ? null
      : {
          secondsRemaining: this.clock.secondsRemaining - (this.race.at - this.clock.at),
          extraLap: this.clock.extraLap,
        };
  }

  getSessionState = (): SessionStateMessage | null => this.sessionState;
  getLastError = (): LiveErrorMessage | null => this.lastError;
  getLapHistories = (): Readonly<Record<string, LapHistoryMessage>> => this.lapHistories;
  isConnected = (): boolean => this.connected;
  getFocusReadyKeys = (): ReadonlySet<string> => this.focusReadyKeys;
  getLapFeed = (): readonly LapFeedEntry[] => this.lapFeed;

  /**
   * One driver's race timeline, created on demand.
   *
   * Created rather than returned-or-null for the same reason `tracesFor` is: a widget mounts before
   * the first snapshot names its driver and holds the reference for its lifetime.
   */
  raceTracesFor(driverKey: string): RaceTraces {
    let traces = this.raceTraces.get(driverKey);
    if (traces === undefined) {
      traces = {
        position: new TraceBuffer(RACE_TRACE_CAPACITY),
        gapToLeaderSeconds: new TraceBuffer(RACE_TRACE_CAPACITY),
      };

      this.raceTraces.set(driverKey, traces);
    }

    return traces;
  }

  /**
   * States which drivers the connection is following, dropping the rest.
   *
   * Called by the connection whenever the set changes. Only the drivers that actually went away
   * lose anything, so dropping one half of a comparison leaves the other half alone.
   */
  setFollowedDrivers(driverKeys: Iterable<string>): void {
    this.followedDriverKeys = new Set(driverKeys);

    if (this.keepOnly(this.followedDriverKeys)) {
      this.emit();
    }
  }

  setConnected(connected: boolean): void {
    if (this.connected !== connected) {
      this.connected = connected;
      this.emit();
    }
  }

  /** Applies one message from the socket. */
  apply(message: LiveViewMessage): void {
    switch (message.type) {
      case 'roomList':
        this.rooms = message.rooms;
        this.emit();
        break;

      case 'sessionState':
        this.sessionState = message;
        this.emit();
        break;

      case 'towerSnapshot':
        this.tower = message;
        this.race = this.raceTracker.push(message);
        this.pushRaceSample(message);
        this.emit();
        break;

      case 'carFrame':
        // A frame for a driver just unfollowed can still be in flight. Dropped here, so one sample
        // of a car nobody asked for never reaches the screen or starts a set of rings that then
        // never advances again.
        if (this.followedDriverKeys.has(message.driverKey)) {
          this.applyCar(message);

          if (message.rate === 'Fast') {
            this.noteStreaming(message.driverKey);
          }
        }
        break;

      case 'lapHistory':
        this.lapHistories = { ...this.lapHistories, [message.driverKey]: message };
        this.updateLapFeed(message);
        this.applyLapHistory(message);
        this.emit();
        break;

      case 'error':
        // A room that is gone is the other half of `interruptFocus`. A socket down longer than the
        // hub's room expiry reconnects and replays a `watchRoom` the hub can no longer honour, and
        // this is how it says so — at which point every driver key in flight stops meaning
        // anything, exactly as it does on a room switch.
        if (message.code === 'unknownRoom' || message.code === 'roomClosed') {
          this.resetFocus();
          this.resetLapHistory();
        }

        this.lastError = message;
        this.emit();
        break;
    }
  }

  /**
   * Records that every followed driver's stream was interrupted, without throwing anything away.
   *
   * The hub keeps a room alive for thirty seconds after its last frame, so a socket that drops and
   * returns inside that window rejoins the same room. The followed set stays: the reconnect states
   * the same subscription again.
   */
  interruptFocus(): void {
    if (this.forgetVisible()) {
      this.emit();
    }
  }

  /** Forgets every followed driver, on leaving a room, where the keys stop naming anyone. */
  resetFocus(): void {
    this.followedDriverKeys = new Set();

    // A gap chart carrying the previous race's order into this one would be worse than an empty
    // chart, because nothing on it would look wrong.
    this.raceTraces.clear();
    this.raceTracker.reset();
    this.race = null;
    this.clock = null;
    this.lastRaceSampleAtMs = Number.NEGATIVE_INFINITY;

    if (this.forgetVisible()) {
      this.emit();
    }
  }

  /** Forgets one driver's history, on collapsing their row. */
  dropLapHistory(driverKey: string): void {
    if (!(driverKey in this.lapHistories)) {
      return;
    }

    const next = { ...this.lapHistories };
    delete next[driverKey];
    this.lapHistories = next;
    this.emit();
  }

  /**
   * Forgets every driver's history and the lap feed built from it, on leaving a room. The feed's
   * high-water marks go too: a driver seen again in a later room starts from a clean seed rather
   * than being compared against a lap number from a different race.
   */
  resetLapHistory(): void {
    if (Object.keys(this.lapHistories).length === 0 && this.lapFeed.length === 0) {
      return;
    }

    this.lapHistories = {};
    this.lapFeed = [];
    this.lastLapFeedLap.clear();
    this.emit();
  }

  /** Dismisses the current error, so the banner can be closed. */
  clearError(): void {
    if (this.lastError !== null) {
      this.lastError = null;
      this.emit();
    }
  }

  /**
   * Reads one frame of a followed car. Runs at frame rate when the frame is fast, so it must not
   * emit for one; for the slower rates it may.
   */
  protected applyCar(_frame: CarFrameMessage): void {}

  /** Takes in what a car says is left on the clock. Null in a session that ends on laps. */
  protected noteClock(clock: RaceClock | null): void {
    // The simulator stops at zero, but where the leader was at zero decides which lap is the last.
    const wasUp = (this.raceClock()?.secondsRemaining ?? 1) <= 0;
    if (clock !== null && clock.secondsRemaining <= 0 && wasUp) {
      return;
    }

    this.clock = clock === null || this.race === null ? null : { ...clock, at: this.race.at };
  }

  /** Derives whatever an app keeps per lap. The caller emits. */
  protected applyLapHistory(_message: LapHistoryMessage): void {}

  /**
   * Drops what is held for drivers no longer followed.
   *
   * @returns Whether React could see any of it. Announced only then, or every subscription change
   * would emit for nothing.
   */
  protected keepOnly(driverKeys: ReadonlySet<string>): boolean {
    const ready = [...this.focusReadyKeys].filter((driverKey) => driverKeys.has(driverKey));
    if (ready.length === this.focusReadyKeys.size) {
      return false;
    }

    this.focusReadyKeys = new Set(ready);
    return true;
  }

  /**
   * Drops everything about the followed cars that React can see, on a disconnect and on leaving a
   * room: a car whose stream has stopped must not still read as live. The hub sends the last slower
   * frames again when a driver is followed again.
   *
   * @returns Whether there was anything to drop.
   */
  protected forgetVisible(): boolean {
    if (this.focusReadyKeys.size === 0) {
      return false;
    }

    this.focusReadyKeys = new Set();
    return true;
  }

  protected emit(): void {
    for (const listener of this.listeners) {
      listener();
    }
  }

  /** Tells React a driver has started streaming: once per stream, never per frame. */
  private noteStreaming(driverKey: string): void {
    if (!this.focusReadyKeys.has(driverKey)) {
      this.focusReadyKeys = new Set(this.focusReadyKeys).add(driverKey);
      this.emit();
    }
  }

  /**
   * Adds one sample to every driver's race rings, at most once per {@link RACE_SAMPLE_INTERVAL_MS}.
   *
   * Gap to leader is derived here, once, from the only gap the wire carries — the one to the car
   * ahead. Summed down the running order, so the leader is at zero and everyone else is however far
   * back the chain of gaps puts them. Deriving it in each widget instead would be the same sum
   * computed several times and, worse, several chances to disagree about it.
   *
   * A driver whose gap ahead is unreported breaks the chain: everyone behind them is then an unknown
   * distance back, so the sum goes NaN and stays NaN for the rest of the order. That is the honest
   * answer — a gap built on a missing link is a guess — and it draws as a hole.
   */
  private pushRaceSample(snapshot: TowerSnapshotMessage): void {
    const now = this.now();
    if (now - this.lastRaceSampleAtMs < RACE_SAMPLE_INTERVAL_MS) {
      return;
    }

    this.lastRaceSampleAtMs = now;

    // By position, because the running order is what the sum walks down. A row without a position
    // cannot be placed in that chain at all.
    const ordered = [...snapshot.drivers]
      .filter((row) => row.position !== null && row.position !== undefined)
      .sort((a, b) => a.position! - b.position!);

    let gapToLeader = 0;

    for (let index = 0; index < ordered.length; index++) {
      const row = ordered[index]!;
      const traces = this.raceTracesFor(row.driverKey);

      if (index > 0) {
        const gapAheadMs = row.gapToCarAheadMs;
        gapToLeader +=
          gapAheadMs === null || gapAheadMs === undefined ? Number.NaN : gapAheadMs / 1000;
      }

      traces.position.push(row.position!);
      traces.gapToLeaderSeconds.push(gapToLeader);
    }
  }

  /**
   * Appends any laps this driver has completed since the last time this ran, to the room-wide feed.
   *
   * Ordered by when each lap was noticed, not by lap number — `LapRecord` carries no completion
   * timestamp, so receipt order is the only ordering available, and it is also the useful one for a
   * feed of what just happened rather than an archive.
   *
   * Seeded silently on the first message for a driver, exactly as `recordEvents` seeds: a driver
   * already many laps into the race must not dump their whole history into the feed the moment
   * they're subscribed. Only laps completed after that first sight are ever appended, which also
   * means closing and reopening the feed loses nothing — the high-water mark persists underneath.
   */
  private updateLapFeed(message: LapHistoryMessage): void {
    const lastSeen = this.lastLapFeedLap.get(message.driverKey);

    const highestLapNumber = message.laps.reduce(
      (max, record) => Math.max(max, record.lapNumber),
      lastSeen ?? Number.NEGATIVE_INFINITY,
    );

    if (lastSeen === undefined) {
      this.lastLapFeedLap.set(message.driverKey, highestLapNumber);
      return;
    }

    const newLaps = message.laps
      .filter((record) => record.lapNumber > lastSeen)
      .sort((a, b) => a.lapNumber - b.lapNumber);

    if (newLaps.length === 0) {
      return;
    }

    this.lastLapFeedLap.set(message.driverKey, highestLapNumber);

    const displayName =
      this.tower?.drivers.find((row) => row.driverKey === message.driverKey)?.displayName ??
      message.driverKey;

    const entries: LapFeedEntry[] = newLaps.map((record) => ({
      id: this.nextLapFeedId++,
      driverKey: message.driverKey,
      displayName,
      lapNumber: record.lapNumber,
      lapTimeMs: record.lapTimeMs ?? null,
      sectorMs: record.sectorMs,
      ...(record.valid === null || record.valid === undefined ? {} : { valid: record.valid }),
    }));

    this.lapFeed = [...this.lapFeed, ...entries].slice(-LAP_FEED_CAPACITY);
  }
}
