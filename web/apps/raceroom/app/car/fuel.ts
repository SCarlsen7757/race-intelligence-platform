import type { LapSummary } from '../telemetry/store';

/**
 * How many laps the burn rate averages over.
 *
 * Five, for the reason the lap-time trend uses five: the question is what the car is drinking *now*,
 * and a longer window carries a first-stint fuel save into a last-stint push. Fuel is a steadier
 * channel than lap time, so this could be shorter — but one lap behind a safety car halves the
 * burn, and a rate that swung on a single such lap would have somebody boxing early.
 */
const BURN_WINDOW = 5;

/**
 * A lap whose fuel use can be believed.
 *
 * Two exclusions, and the second is the one that matters. A lap with no reading is obvious. A lap
 * where the tank went **up** is a refuelling stop, and its "use" is a large negative number that
 * would drag a five-lap mean below zero and report a car generating fuel. Filtering on a positive
 * burn is a cheaper and more certain test than trying to spot the stop itself, which the wire
 * describes only for the local car and only sometimes.
 *
 * A lap of exactly zero is excluded with them: fuel use can be switched off entirely in RaceRoom,
 * and a tank that never moves is not a car doing nought litres a lap, it is a session where the
 * question does not apply.
 */
function burnOf(lap: LapSummary): number | null {
  const used = lap.fuelUsedLiters;
  return used !== null && used !== undefined && used > 0 ? used : null;
}

/** What the tank is doing, as far as completed laps can say. */
export interface FuelModel {
  /** Mean litres per lap over the last {@link BURN_WINDOW} believable laps. */
  burnPerLap: number | null;
  /** How many laps that rate was averaged over, so the readout can say how sure it is. */
  lapsMeasured: number;
}

/**
 * The burn rate, from the laps that can speak to it.
 *
 * Exported because it is the whole model: everything else in this file is presentation, and when a
 * real fuel model arrives in `RaceIntelligence.Strategy` this is the function it replaces.
 */
export function modelFrom(laps: readonly LapSummary[]): FuelModel {
  const burns: number[] = [];

  for (const lap of laps) {
    const burn = burnOf(lap);
    if (burn !== null) {
      burns.push(burn);
    }
  }

  const window = burns.slice(-BURN_WINDOW);
  if (window.length === 0) {
    return { burnPerLap: null, lapsMeasured: 0 };
  }

  return {
    burnPerLap: window.reduce((total, burn) => total + burn, 0) / window.length,
    lapsMeasured: window.length,
  };
}
