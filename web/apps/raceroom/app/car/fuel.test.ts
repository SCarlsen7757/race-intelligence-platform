import { describe, expect, it } from 'vitest';
import type { LapSummary } from '../telemetry/store';
import { modelFrom } from './fuel';

function summary(lapNumber: number, fuelUsedLiters: number | null): LapSummary {
  return { lapNumber, fuelLeftLiters: null, fuelUsedLiters, tyreWear: null, lapTimeMs: 90_000 };
}

describe('the fuel model', () => {
  it('averages the burn over the recent laps rather than trusting the last one', () => {
    // The last lap alone would report 1.0 — a safety-car lap, and a rate that would have somebody
    // staying out four laps too long.
    const model = modelFrom([summary(1, 3), summary(2, 3), summary(3, 1)]);

    expect(model.burnPerLap).toBeCloseTo(7 / 3);
    expect(model.lapsMeasured).toBe(3);
  });

  /**
   * A refuelling stop makes a lap's use negative, and the store keeps it negative on purpose. Left
   * in the mean it would drag the rate below zero and report a car making fuel.
   */
  it('ignores the lap the car refuelled on', () => {
    const model = modelFrom([summary(1, 3), summary(2, -40), summary(3, 3)]);

    expect(model.burnPerLap).toBe(3);
    expect(model.lapsMeasured).toBe(2);
  });

  /** Fuel use can be switched off entirely, and a tank that never moves is not a car burning zero. */
  it('treats a tank that never moves as no reading rather than as no consumption', () => {
    const model = modelFrom([summary(1, 0), summary(2, 0)]);

    expect(model.burnPerLap).toBeNull();
    expect(model.lapsMeasured).toBe(0);
  });

  it('reports nothing before a lap has been completed', () => {
    expect(modelFrom([]).burnPerLap).toBeNull();
    expect(modelFrom([summary(1, null)]).burnPerLap).toBeNull();
  });
});
