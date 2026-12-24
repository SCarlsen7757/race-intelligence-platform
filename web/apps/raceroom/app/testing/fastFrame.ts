import type { FocusFrame } from '../telemetry/contracts';

/** A fast frame of a car that stands still, for a test to fill in the part it is about. */
export function fastFrame(values: Partial<FocusFrame> = {}): FocusFrame {
  return {
    driverKey: 'me',
    capturedAtUtc: '2026-01-01T00:00:00Z',
    simulationTime: 0,
    lapNumber: 1,
    sector: 1,
    speedMetersPerSecond: 0,
    steering: 0,
    engineRpm: 0,
    fuelLeftLiters: 0,
    brakePressureKiloNewtons: [],
    ...values,
  };
}
