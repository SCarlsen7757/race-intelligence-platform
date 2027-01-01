import type { LiveViewCommand, LiveViewMessage } from './contracts';
import { hubSocketUrl } from './hubUrl';
import { readMessage } from './readMessage';
import type { LiveStore } from './store';

const FIRST_RECONNECT_DELAY_MS = 500;
const MAX_RECONNECT_DELAY_MS = 10_000;

/** The hub sends the list of sessions every 5 seconds, and a connection to a program that hangs gives no error. */
export const SILENCE_MS = 15_000;

/** The connection to the hub. It reconnects by itself, and then asks again for what was watched. */
export class LiveConnection {
  private socket: WebSocket | null = null;
  private reconnectDelay = FIRST_RECONNECT_DELAY_MS;
  private reconnectTimer: number | null = null;
  private silenceTimer: number | null = null;
  private heardAt = 0;
  private closed = false;

  private watchedRoomId: string | null = null;

  private focusedDriverKeys: ReadonlySet<string> = new Set();

  // How many want the laps of each driver: an open row and the lap feed can want the same one.
  private readonly lapHistoryDriverKeys = new Map<string, number>();

  /**
   * Whether the hub has closed the watched room. The page keeps what it has, and asks for nothing more. A replay can come back in
   * the same room.
   */
  private roomIsGone = false;

  constructor(private readonly store: LiveStore) {}

  connect(): void {
    this.closed = false;
    this.open();
  }

  /** Closes for good. */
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

  /** `null` leaves the room. */
  watchRoom(roomId: string | null): void {
    if (this.watchedRoomId === roomId) {
      return;
    }

    this.watchedRoomId = roomId;
    this.roomIsGone = false;
    this.clearRoomError();

    // A driver key only means something within its room.
    this.focusedDriverKeys = new Set();
    this.lapHistoryDriverKeys.clear();
    this.store.resetFocus();
    this.store.resetLapHistory();

    this.send({ type: 'watchRoom', roomId });
  }

  /** Follows exactly these drivers. One that stays keeps its data. */
  focusDrivers(driverKeys: readonly string[]): void {
    const next = new Set(driverKeys);
    const added = [...next].filter((key) => !this.focusedDriverKeys.has(key));
    const removed = [...this.focusedDriverKeys].filter((key) => !next.has(key));

    if (added.length === 0 && removed.length === 0) {
      return;
    }

    this.focusedDriverKeys = next;

    // The hub can't send what is dropped now again.
    if (this.roomIsGone) {
      return;
    }

    // Before the commands, so that a frame on its way for a dropped driver is refused.
    this.store.setFollowedDrivers(next);

    for (const driverKey of removed) {
      this.send({ type: 'unfocusDriver', driverKey });
    }

    for (const driverKey of added) {
      this.send({ type: 'focusDriver', driverKey });
    }
  }

  /** Can be called several times for a driver. Each call needs its own `unsubscribeLapHistory`. */
  subscribeLapHistory(driverKey: string): void {
    const count = this.lapHistoryDriverKeys.get(driverKey) ?? 0;
    this.lapHistoryDriverKeys.set(driverKey, count + 1);

    if (count === 0 && !this.roomIsGone) {
      this.send({ type: 'subscribeLapHistory', driverKey });
    }
  }

  /** Ends it when nobody else wants the driver's laps. */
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

      // The hub remembers nothing about a viewer from before.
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
        // One message that can't be read is no reason to close the connection.
        return;
      }

      if (this.concernsThisRoom(message)) {
        this.store.apply(message);
      }
    };

    socket.onclose = () => this.lost();

    // The close event follows, and reconnects.
    socket.onerror = () => socket.close();
  }

  private lost(): void {
    this.stopListeningForSilence();
    this.store.setConnected(false);

    // Keeps the data, as the hub keeps the room for 30 seconds. The gap is drawn as a gap.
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

        // The close event would wait for an answer that doesn't come.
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

  private stateSubscriptions(): void {
    if (this.watchedRoomId === null) {
      return;
    }

    this.send({ type: 'watchRoom', roomId: this.watchedRoomId });

    this.store.setFollowedDrivers(this.focusedDriverKeys);

    for (const driverKey of this.focusedDriverKeys) {
      this.send({ type: 'focusDriver', driverKey });
    }

    for (const driverKey of this.lapHistoryDriverKeys.keys()) {
      this.send({ type: 'subscribeLapHistory', driverKey });
    }
  }

  /** Whether the page should use the message. Also notices when the watched room goes or comes back. */
  private concernsThisRoom(message: LiveViewMessage): boolean {
    if (message.type === 'error') {
      if (message.code === 'roomClosed') {
        // Was on its way when another room was chosen.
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

  /** An error about a room is over when another one is watched, or when it is back. */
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
    // Not queued: `stateSubscriptions` asks for everything when the connection is back.
    if (this.socket?.readyState === WebSocket.OPEN) {
      this.socket.send(JSON.stringify(command));
    }
  }
}
