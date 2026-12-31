import type { LiveViewCommand, LiveViewMessage } from './contracts';
import { hubSocketUrl } from './hubUrl';
import { readMessage } from './readMessage';
import type { LiveStore } from './store';

const FIRST_RECONNECT_DELAY_MS = 500;
const MAX_RECONNECT_DELAY_MS = 10_000;

/**
 * The hub sends the list of sessions every five seconds. After this long without anything it has stopped answering, and
 * there may be another one that does. A connection to a program that hangs gives no error by itself.
 */
export const SILENCE_MS = 15_000;

/**
 * The dashboard's connection to the hub.
 *
 * Reconnects on its own, with capped exponential backoff, and re-sends whatever the viewer was
 * watching once it is back. That last part is what makes a dropped connection invisible: the hub
 * keeps a room alive for thirty seconds after its last frame, so a socket that drops and returns
 * inside that window resumes the same room rather than sending the user back to the list.
 */
export class LiveConnection {
  private socket: WebSocket | null = null;
  private reconnectDelay = FIRST_RECONNECT_DELAY_MS;
  private reconnectTimer: number | null = null;
  private silenceTimer: number | null = null;
  private heardAt = 0;
  private closed = false;

  private watchedRoomId: string | null = null;

  // A set, not a single key: several drivers can be compared side by side, and the hub conflates
  // each one's 60 Hz stream separately.
  private focusedDriverKeys: ReadonlySet<string> = new Set();

  // A refcount, not a set: several tower rows can be expanded at once, and the room-wide lap feed
  // subscribes the same drivers independently of any row being expanded. Two unrelated owners can
  // therefore want the same driverKey at once, so an unsubscribe from one must not silence the
  // other — the wire command is only sent on the true 0→1 and 1→0 edges.
  private readonly lapHistoryDriverKeys = new Map<string, number>();

  /**
   * Whether the hub has closed the watched room. Everything the page has of it is kept then, and nothing
   * more is asked for: the hub can't send any of it again. A replay can come back in the same room, and is
   * then on the list again.
   */
  private roomIsGone = false;

  constructor(private readonly store: LiveStore) {}

  connect(): void {
    this.closed = false;
    this.open();
  }

  /** Closes for good. Cancels any pending reconnect rather than letting it fire after teardown. */
  dispose(): void {
    this.closed = true;
    this.stopListeningForSilence();

    if (this.reconnectTimer !== null) {
      window.clearTimeout(this.reconnectTimer);
      this.reconnectTimer = null;
    }

    this.socket?.close();
    this.socket = null;
  }

  /** Subscribes to a room's timing tower, or leaves the current one with `null`. */
  watchRoom(roomId: string | null): void {
    if (this.watchedRoomId === roomId) {
      return;
    }

    this.watchedRoomId = roomId;
    this.roomIsGone = false;
    this.clearRoomError();

    // Mirrors what the hub does on its side: a driver key is only meaningful within a room, so a
    // focus cannot survive a room switch. Clearing it here as well keeps the reconnect replay
    // below from re-sending a focus that belongs to the room we just left. The same argument
    // applies to every open lap-history subscription.
    this.focusedDriverKeys = new Set();
    this.lapHistoryDriverKeys.clear();
    this.store.resetFocus();
    this.store.resetLapHistory();

    this.send({ type: 'watchRoom', roomId });
  }

  /**
   * Follows exactly these drivers at full rate, adding and dropping to match.
   *
   * Stated as the whole set rather than one driver at a time because that is what the URL says — the
   * caller knows which cars should be on screen, not which changed. The diff is what keeps the
   * promise that matters: dropping one half of a comparison sends a single `unfocusDriver` and
   * leaves the other half's subscription, and therefore its rings, completely untouched.
   */
  focusDrivers(driverKeys: readonly string[]): void {
    const next = new Set(driverKeys);
    const added = [...next].filter((key) => !this.focusedDriverKeys.has(key));
    const removed = [...this.focusedDriverKeys].filter((key) => !next.has(key));

    if (added.length === 0 && removed.length === 0) {
      return;
    }

    this.focusedDriverKeys = next;

    // Nobody sends what is dropped now a second time.
    if (this.roomIsGone) {
      return;
    }

    // Before the commands, so a frame already in flight for a dropped driver is refused rather than
    // landing in rings the panel has stopped reading.
    this.store.setFollowedDrivers(next);

    for (const driverKey of removed) {
      this.send({ type: 'unfocusDriver', driverKey });
    }

    for (const driverKey of added) {
      this.send({ type: 'focusDriver', driverKey });
    }
  }

  /**
   * Asks for one driver's completed laps, and keeps receiving them until every caller that asked
   * has let go. Safe to call more than once for the same driver from independent owners — only the
   * first caller actually sends the wire command.
   */
  subscribeLapHistory(driverKey: string): void {
    const count = this.lapHistoryDriverKeys.get(driverKey) ?? 0;
    this.lapHistoryDriverKeys.set(driverKey, count + 1);

    if (count === 0 && !this.roomIsGone) {
      this.send({ type: 'subscribeLapHistory', driverKey });
    }
  }

  /**
   * Lets go of one driver's lap history. Only sent to the hub, and only dropped from the store,
   * once every caller that subscribed has unsubscribed — a collapsed row while the lap feed still
   * wants the same driver must not silence it, and vice versa.
   *
   * Sent rather than merely forgotten locally: a collapsed row that kept receiving history would
   * have the hub building and queueing a snapshot per lap for something nobody is looking at.
   */
  unsubscribeLapHistory(driverKey: string): void {
    const count = this.lapHistoryDriverKeys.get(driverKey);
    if (count === undefined) {
      return;
    }

    if (count > 1) {
      this.lapHistoryDriverKeys.set(driverKey, count - 1);
      return;
    }

    this.lapHistoryDriverKeys.delete(driverKey);
    if (!this.roomIsGone) {
      this.send({ type: 'unsubscribeLapHistory', driverKey });
      this.store.dropLapHistory(driverKey);
    }
  }

  private open(): void {
    const socket = new WebSocket(hubSocketUrl());
    this.socket = socket;
    this.heardAt = performance.now();
    this.listenForSilence();

    socket.onopen = () => {
      this.reconnectDelay = FIRST_RECONNECT_DELAY_MS;
      this.store.setConnected(true);

      // Re-state the subscription. The hub holds no memory of a viewer across connections — it
      // deliberately keeps no per-viewer identity — so a reconnect that said nothing would receive
      // only the room list and leave a tower frozen on screen looking live.
      if (!this.roomIsGone) {
        this.stateSubscriptions();
      }
    };

    socket.onmessage = (event: MessageEvent<string>) => {
      this.heardAt = performance.now();
      let message: LiveViewMessage;
      try {
        message = readMessage(event.data);
      } catch {
        // A frame the hub could not have sent. Dropping it beats tearing down a working
        // connection over one unparseable message.
        return;
      }

      if (this.concernsThisRoom(message)) {
        this.store.apply(message);
      }
    };

    socket.onclose = () => this.lost();

    // A failed connection fires error then close; the reconnect is scheduled from close alone so
    // it is not scheduled twice.
    socket.onerror = () => socket.close();
  }

  private lost(): void {
    this.stopListeningForSilence();
    this.store.setConnected(false);

    // Interrupted, not reset. The hub holds the room for thirty seconds after its last frame so
    // this socket can come back to it, and throwing the rings away here would mean a two-second
    // hiccup costs a minute of pedal trace. The gap is recorded instead, and drawn as a gap.
    this.store.interruptFocus();

    this.scheduleReconnect();
  }

  private listenForSilence(): void {
    this.stopListeningForSilence();
    this.silenceTimer = window.setTimeout(
      () => {
        if (performance.now() - this.heardAt < SILENCE_MS) {
          this.listenForSilence();
          return;
        }

        // Not left to its close event, which waits for an answer that doesn't come.
        const socket = this.socket;
        if (socket !== null) {
          socket.onopen = socket.onmessage = socket.onclose = socket.onerror = null;
          socket.close();
        }

        this.lost();
      },
      this.heardAt + SILENCE_MS - performance.now(),
    );
  }

  private stopListeningForSilence(): void {
    if (this.silenceTimer !== null) {
      window.clearTimeout(this.silenceTimer);
      this.silenceTimer = null;
    }
  }

  /** Asks for the room, the cars and the laps that are wanted, from a hub that knows of none of them. */
  private stateSubscriptions(): void {
    if (this.watchedRoomId === null) {
      return;
    }

    this.send({ type: 'watchRoom', roomId: this.watchedRoomId });

    // Stated unconditionally because the replay has to be idempotent: the set may have changed while
    // the socket was down.
    this.store.setFollowedDrivers(this.focusedDriverKeys);

    for (const driverKey of this.focusedDriverKeys) {
      this.send({ type: 'focusDriver', driverKey });
    }

    for (const driverKey of this.lapHistoryDriverKeys.keys()) {
      this.send({ type: 'subscribeLapHistory', driverKey });
    }
  }

  /** Notices when the watched room goes, and drops the errors that say nothing about it. */
  private concernsThisRoom(message: LiveViewMessage): boolean {
    if (message.type === 'error') {
      if (message.code === 'roomClosed') {
        // Still on its way when another room was chosen.
        if (message.roomId !== this.watchedRoomId) {
          return false;
        }

        this.roomIsGone = true;
      }

      // The answer to what was asked together with a room that turned out to be gone.
      return !(this.roomIsGone && message.code === 'notWatchingRoom');
    }

    if (
      this.roomIsGone &&
      message.type === 'roomList' &&
      message.rooms.some((room) => room.roomId === this.watchedRoomId)
    ) {
      this.roomIsGone = false;
      this.clearRoomError();
      this.stateSubscriptions();
    }

    return true;
  }

  /** The error about a room that has gone is over when another one is watched, or when it is back. */
  private clearRoomError(): void {
    if (this.store.getLastError()?.roomId !== undefined) {
      this.store.clearError();
    }
  }

  private scheduleReconnect(): void {
    if (this.closed || this.reconnectTimer !== null) {
      return;
    }

    this.reconnectTimer = window.setTimeout(() => {
      this.reconnectTimer = null;
      if (!this.closed) {
        this.open();
      }
    }, this.reconnectDelay);

    this.reconnectDelay = Math.min(this.reconnectDelay * 2, MAX_RECONNECT_DELAY_MS);
  }

  private send(command: LiveViewCommand): void {
    // Silently dropped while disconnected, deliberately. The intent is already recorded in
    // watchedRoomId/focusedDriverKeys/lapHistoryDriverKeys and replayed on reconnect, so queueing
    // the command as well would send it twice.
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify(command));
    }
  }
}
