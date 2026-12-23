import type { CarFrameMessage, LiveRate } from '@race-intelligence/shared/live/contracts.ts';
import type { FocusFrame, SlowFrame, StintFrame } from '../telemetry/contracts';

/** What the RaceRoom collector sends at each rate. */
interface Frames {
  Fast: FocusFrame;
  Medium: StintFrame;
  Slow: SlowFrame;
}

/** Wraps a frame the way the hub delivers it, with the driver and time outside the payload. */
export function carFrame<R extends LiveRate>(rate: R, frame: Frames[R]): CarFrameMessage {
  const { driverKey, capturedAtUtc, ...payload } = frame;
  return { type: 'carFrame', roomId: 'room', driverKey, capturedAtUtc, rate, payload };
}
