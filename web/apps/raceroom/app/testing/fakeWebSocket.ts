import type { LiveViewCommand, LiveViewMessage } from '@race-intelligence/shared/live/contracts.ts';

/**
 * A stand-in for the browser's WebSocket that a test can push messages into and read commands out
 * of.
 *
 * jsdom has no WebSocket, so something has to fill the gap regardless. Making it scriptable turns
 * that necessity into the one test that covers the whole frontend path — router, provider, socket,
 * store, and every screen — against exactly the message shapes the hub's own contract tests pin.
 */
export class FakeWebSocket {
  static readonly OPEN = 1;
  static instances: FakeWebSocket[] = [];

  readyState = FakeWebSocket.OPEN;
  sent: LiveViewCommand[] = [];

  onopen: (() => void) | null = null;
  onmessage: ((event: MessageEvent<string>) => void) | null = null;
  onclose: (() => void) | null = null;
  onerror: (() => void) | null = null;

  constructor(public readonly url: string) {
    FakeWebSocket.instances.push(this);
    // Asynchronous, as a real socket is: the app must not depend on being open synchronously.
    queueMicrotask(() => this.onopen?.());
  }

  send(data: string): void {
    this.sent.push(JSON.parse(data) as LiveViewCommand);
  }

  close(): void {
    this.readyState = 3;
    this.onclose?.();
  }

  /** Delivers a message from the hub. When the page still draws the one before, it draws this one later. */
  receive(message: LiveViewMessage): void {
    this.onmessage?.(new MessageEvent('message', { data: JSON.stringify(message) }));
  }

  /** Delivers a message from the hub, and has the page draw it at once, as when the tab is shown. */
  deliver(message: LiveViewMessage): void {
    this.receive(message);
    document.dispatchEvent(new Event('visibilitychange'));
  }
}

export function socket(): FakeWebSocket {
  const instance = FakeWebSocket.instances.at(-1);
  if (instance === undefined) {
    throw new Error('The app never opened a socket.');
  }

  return instance;
}

/** Every command sent across every socket this test opened, in order. */
export function allSent(): LiveViewCommand[] {
  return FakeWebSocket.instances.flatMap((instance) => instance.sent);
}
