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
import { afterPaint } from './afterPaint';

/**
 * Seconds of the session without a frame of a followed car, after which what it said last is old. The timing goes on
 * while a driver sits in the garage or watches somebody else, and their car then sends nothing.
 *
 * More than the four seconds between two slow frames in a replay at four times the speed.
 */
const CAR_SILENT_AFTER = 5;

/** How often a hidden page is drawn. Nobody looks at it. */
const HIDDEN_EVERY_MS = 1000;

/** Timing comes ten times a second. This is more than a short network hiccup. */
const SILENT_AFTER_MS = 3000;

/** Who sends telemetry in which room, whatever their order is. */
const withTelemetry = (tower: TowerSnapshotMessage): string =>
  tower.drivers
    .filter(({ tier }) => tier === 'Self')
    .map(({ driverKey }) => `${tower.roomId} ${driverKey}`)
    .sort()
    .join();

/** The hub sends the last timing again to who opens a room, and that can be an old one. */
const isSentAgain = (tower: TowerSnapshotMessage, before: TowerSnapshotMessage): boolean =>
  tower.roomId === before.roomId &&
  tower.capturedAtUtc === before.capturedAtUtc &&
  tower.sessionSeconds === before.sessionSeconds;

/**
 * What every simulator's dashboard shows: the rooms, the tower, the laps and the running order.
 *
 * **A followed car's telemetry is not here.** What a car reports is its simulator's business, so an
 * app extends this class and reads the frames in {@link applyCar}. This one only knows which cars
 * are followed.
 *
 * **The 60 Hz rule.** Fast frames never reach React: a `setState` per frame is a full render sixty
 * times a second, and drops frames on a laptop long before it does on a desktop. An app keeps them
 * in plain fields and paints from `requestAnimationFrame`. Everything else changes ten times a
 * second at most and goes through React normally. {@link subscribe} is what React binds to, and it
 * is deliberately not called for fast frames.
 *
 * **One drawing at a time.** Every message is taken in at once, but a slow device needs longer to draw
 * the page than it takes for the next one to come. What comes steadily is told with {@link emitSoon}, which
 * waits until the last drawing is on the screen and all that came meanwhile is read. Otherwise the page
 * would fall further behind for as long as it is open.
 *
 * So React doesn't see every state. What has to be noticed when it passes is noticed in {@link apply}, such as that
 * somebody has finished. And a component that is drawn for a reason of its own reads what is newest, and is ahead of
 * the others until the next drawing. None may count on another part of the store being just as new.
 */
export class LiveStore {
  /**
   * The drivers the connection has actually subscribed to.
   *
   * Frames for anyone else are dropped. A frame for a driver just unfollowed can still be in flight
   * when the subscription changes, and admitting it would leave a car on screen that nobody asked
   * for, and then never moves again.
   */
  private followedDriverKeys: ReadonlySet<string> = new Set();

  private rooms: LiveRoomSummary[] = [];
  private tower: TowerSnapshotMessage | null = null;
  private sessionState: SessionStateMessage | null = null;

  private readonly raceTracker = new RaceTracker();
  private race: RaceState | null = null;
  /** With the moment it was right, on the clock of the timing. */
  private clock: (RaceClock & { readonly at: number }) | null = null;

  /**
   * The timing with which a followed car was last heard, on its clock, which stands still in a paused replay. One for all
   * of them, as the page follows one driver at a time.
   */
  private carHeardAt: number | null = null;
  /** Whether one was heard since the last timing. That one can be old when another collector takes over. */
  private carHeard = false;
  /** How many seconds old it was. */
  private carAge = 0;

  private lastError: LiveErrorMessage | null = null;
  private moved: Readonly<Record<string, string>> = {};
  private connected = false;

  // Keyed by driver so several expanded rows can be held at once. Replaced rather than mutated:
  // useSyncExternalStore compares snapshots by identity, and a mutated map would never look
  // changed.
  private lapHistories: Readonly<Record<string, LapHistoryMessage>> = {};

  private readonly listeners = new Set<() => void>();
  /** Whether what the listeners were told last is not on the screen yet. */
  private drawing = false;
  /** Whether something has come since that they were not told. */
  private untold = false;
  private toldAt = 0;
  /** When the last timing came, and not when it was drawn. */
  private towerCameAt = Infinity;
  private silence: ReturnType<typeof setTimeout> | undefined;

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
  /** Whether the timing is old, because nothing newer has come for a while. */
  isSilent = (): boolean => performance.now() - this.towerCameAt >= SILENT_AFTER_MS;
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
  /** Where rooms have gone that became part of another one. */
  getMoved = (): Readonly<Record<string, string>> => this.moved;
  getLastError = (): LiveErrorMessage | null => this.lastError;
  getLapHistories = (): Readonly<Record<string, LapHistoryMessage>> => this.lapHistories;
  isConnected = (): boolean => this.connected;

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

      case 'towerSnapshot': {
        const before = this.tower;
        const wasSilent = this.isSilent();
        const isSameTelemetry = before !== null && withTelemetry(before) === withTelemetry(message);
        this.tower = message;
        if (before === null || !isSentAgain(message, before)) {
          this.towerCameAt = performance.now();
          clearTimeout(this.silence);
          // A little later, so that it is silent by then on a clock that is rounded.
          this.silence = setTimeout(() => this.emit(), SILENT_AFTER_MS + 10);
        }

        if (this.race !== null && this.race.at - message.sessionSeconds > CAR_SILENT_AFTER) {
          // The hub was started again and counts the same session from the beginning.
          this.clock = null;
          this.carHeardAt = null;
        }

        this.race = this.raceTracker.push(message);
        if (this.carHeard) {
          this.carHeard = false;
          this.carHeardAt = Math.max(this.carHeardAt ?? -Infinity, this.race.at - this.carAge);
        } else if (this.carHeardAt !== null && this.race.at - this.carHeardAt > CAR_SILENT_AFTER) {
          this.carHeardAt = null;
          this.interruptFocus();
        }

        // A car is only followed once this was told, and the hub sends nothing of it before. And the page may not go on
        // saying that the timing is old.
        if (isSameTelemetry && wasSilent === this.isSilent()) {
          this.emitSoon();
        } else {
          this.emit();
        }
        break;
      }

      case 'carFrame': {
        if (!this.followedDriverKeys.has(message.driverKey)) {
          break;
        }

        const age = Math.max(0, (this.race?.at ?? 0) - message.sessionSeconds);
        if (age > CAR_SILENT_AFTER) {
          this.applyOldCar(message);
        } else {
          // The last slow frame can come after a fast one that is newer.
          this.carAge = this.carHeard ? Math.min(this.carAge, age) : age;
          this.carHeard = true;
          this.applyCar(message);
          if (this.lastError?.driverKey === message.driverKey) {
            this.clearError();
          }
        }
        break;
      }

      case 'lapHistory':
        this.lapHistories = { ...this.lapHistories, [message.driverKey]: message };
        this.applyLapHistory(message);
        this.emitSoon();
        break;

      case 'roomMoved':
        this.moved = {
          // It exists, whatever was said of it before.
          ...Object.fromEntries(
            Object.entries(this.moved).filter(([roomId]) => roomId !== message.movedTo),
          ),
          [message.roomId]: message.movedTo,
        };
        this.emit();
        break;

      case 'error':
        // Nothing more comes from a session that is over, but what it was is still true. A socket that was
        // down for longer than the hub keeps a room hears about it as an unknown room.
        if (message.code === 'roomClosed') {
          this.interruptFocus();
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
    this.raceTracker.reset();
    const hadRace = this.race !== null;
    this.race = null;
    this.clock = null;
    this.carHeardAt = null;
    this.carHeard = false;

    if (this.forgetVisible() || hadRace) {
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

  /** Forgets every driver's history, on leaving a room. */
  resetLapHistory(): void {
    if (Object.keys(this.lapHistories).length === 0) {
      return;
    }

    this.lapHistories = {};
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
   * emit for one; for the slower rates it may, with {@link emitSoon}.
   */
  protected applyCar(_frame: CarFrameMessage): void {}

  /**
   * Reads one frame that says nothing any more of how the car is: the driver has sent nothing since, and is followed only
   * now. Only what is true of the session may be taken from it.
   */
  protected applyOldCar(_frame: CarFrameMessage): void {}

  /**
   * Takes in what a car says is left on the clock, unless another car has said it later.
   *
   * @param clock Null in a session that ends on laps, and while the simulator doesn't say.
   * @param at When it was so, on the clock of the timing.
   */
  protected noteClock(clock: RaceClock | null, at: number): void {
    if (clock === null || (this.clock !== null && at < this.clock.at)) {
      return;
    }

    // The simulator stops at zero, but where the leader was at zero decides which lap is the last.
    const wasUp = (this.raceClock()?.secondsRemaining ?? 1) <= 0;
    if (clock.secondsRemaining <= 0 && wasUp) {
      return;
    }

    this.clock = { ...clock, at };
  }

  /** Derives whatever an app keeps per lap. The caller emits. */
  protected applyLapHistory(_message: LapHistoryMessage): void {}

  /**
   * Drops what is held for drivers no longer followed.
   *
   * @returns Whether React could see any of it. Announced only then, or every subscription change
   * would emit for nothing.
   */
  protected keepOnly(_driverKeys: ReadonlySet<string>): boolean {
    return false;
  }

  /**
   * Drops everything about the followed cars that React can see, on a disconnect and on leaving a
   * room: a car whose stream has stopped must not still read as live. The hub sends the last slower
   * frames again when a driver is followed again.
   *
   * @returns Whether there was anything to drop.
   */
  protected forgetVisible(): boolean {
    return false;
  }

  /** Tells the listeners at once. */
  protected emit(): void {
    this.untold = false;
    this.toldAt = performance.now();
    if (!this.drawing) {
      this.drawing = true;
      afterPaint(() => {
        this.drawing = false;
        if (this.untold) {
          this.emit();
        }
      });
    }

    for (const listener of this.listeners) {
      listener();
    }
  }

  /** Tells the listeners at once too, unless they are still drawing. Then it is when they are done, and only once. */
  protected emitSoon(): void {
    // The timers of a hidden tab can be a minute late, but its messages are not. The last one before they stop waits
    // until the tab is shown.
    const due = document.hidden && performance.now() - this.toldAt >= HIDDEN_EVERY_MS;
    if (this.drawing && !due) {
      this.untold = true;
    } else {
      this.emit();
    }
  }
}
