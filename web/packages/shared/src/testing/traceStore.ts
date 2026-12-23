import type { CarFrameMessage } from '../live/contracts';
import { LiveStore } from '../live/store';
import { TraceBuffer } from '../live/traceBuffer';

/** The two channels the made-up simulator in these tests sends. */
interface Pedals {
  throttle?: number | null;
  brake?: number | null;
}

/**
 * A store for a made-up simulator, for testing shared code that needs a car to be streaming.
 *
 * It keeps its traces the way an app is expected to: added to by frames, broken by an interruption,
 * dropped on leaving the room.
 */
export class TraceStore extends LiveStore {
  private readonly traces = new Map<string, { throttle: TraceBuffer; brake: TraceBuffer }>();

  tracesFor(driverKey: string) {
    let traces = this.traces.get(driverKey);
    if (traces === undefined) {
      traces = { throttle: new TraceBuffer(), brake: new TraceBuffer() };
      this.traces.set(driverKey, traces);
    }

    return traces;
  }

  override interruptFocus(): void {
    for (const { throttle, brake } of this.traces.values()) {
      throttle.push(Number.NaN);
      brake.push(Number.NaN);
    }

    super.interruptFocus();
  }

  override resetFocus(): void {
    this.traces.clear();
    super.resetFocus();
  }

  protected override applyCar({ driverKey, payload }: CarFrameMessage): void {
    const { throttle, brake } = payload as Pedals;
    const traces = this.tracesFor(driverKey);
    traces.throttle.push(throttle ?? Number.NaN);
    traces.brake.push(brake ?? Number.NaN);
  }
}

/** One fast frame from the made-up simulator. */
export function pedalFrame(driverKey: string, pedals: Pedals = {}): CarFrameMessage {
  return {
    type: 'carFrame',
    roomId: 'room',
    driverKey,
    capturedAtUtc: '2026-08-16T12:00:00Z',
    rate: 'Fast',
    payload: { throttle: 1, brake: 0, ...pedals },
  };
}
