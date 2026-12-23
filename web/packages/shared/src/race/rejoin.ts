import type { RaceCar } from './RaceTracker';

/** A car next to where the driver comes out. */
export interface Neighbour {
  readonly car: RaceCar;
  readonly seconds: number;
  /** Whole laps the car is behind the driver, or ahead when below zero. */
  readonly lapsDown: number;
}

/** Where a driver comes out after a stop. */
export interface Rejoin {
  /** Place on the circle, 0 to 1. */
  readonly share: number;
  readonly position: number;
  /** The position if every car that is in the pit lane now gets out in front. */
  readonly worst: number;
  /** The smallest change to the stop that gives another position. */
  readonly change: { readonly seconds: number; readonly position: number } | null;
  readonly ahead: Neighbour | null;
  readonly behind: Neighbour | null;
}

/** Further than this from the estimate, another position is no longer interesting. */
const NEAR_SECONDS = 3;
const STEP_SECONDS = 0.1;

export const wrap = (value: number): number => ((value % 1) + 1) % 1;

/**
 * Seconds that a car is behind another on the track, whatever lap either is on. Null when a place or
 * the pace is unknown.
 */
export function secondsBehind(car: RaceCar, other: RaceCar): number | null {
  return car.share === null || other.share === null || other.pace === null
    ? null
    : wrap(other.share - car.share) * other.pace;
}

/**
 * Where the driver would be after losing this many seconds. Everybody else keeps going.
 *
 * Null when the driver's own place, lap or pace is unknown, or the driver is already in the pits.
 */
export function rejoin(
  cars: readonly RaceCar[],
  driverKey: string,
  lossSeconds: number,
): Rejoin | null {
  const driver = cars.find((car) => car.row.driverKey === driverKey);
  if (driver === undefined || driver.laps === null || driver.pace === null || driver.inPit) {
    return null;
  }

  const { laps, pace } = driver;
  const others = cars.filter((car) => car !== driver);
  const after = (loss: number) => laps - loss / pace;
  /** A car in the pits that is ahead now has less left of its stop than the driver, so it stays ahead. */
  const positionAt = (loss: number, everyPitCar: boolean) =>
    1 +
    others.filter(
      (car) => car.laps !== null && car.laps > (car.inPit && !everyPitCar ? laps : after(loss)),
    ).length;

  const place = after(lossSeconds);
  const position = positionAt(lossSeconds, false);
  const neighbour = (direction: 1 | -1): Neighbour | null =>
    others
      .filter((car) => !car.inPit && car.share !== null)
      .map((car) => {
        const share = wrap(direction * (car.share! - place));
        return {
          car,
          seconds: share * pace,
          lapsDown: car.laps === null ? 0 : Math.round(place + direction * share - car.laps),
        };
      })
      .reduce<Neighbour | null>(
        (near, next) => (near === null || next.seconds < near.seconds ? next : near),
        null,
      );

  let change: Rejoin['change'] = null;
  for (let step = 1; step * STEP_SECONDS <= NEAR_SECONDS && change === null; step++) {
    for (const seconds of [-step * STEP_SECONDS, step * STEP_SECONDS]) {
      const other = lossSeconds + seconds < 0 ? position : positionAt(lossSeconds + seconds, false);
      if (change === null && other !== position) {
        change = { seconds, position: other };
      }
    }
  }

  return {
    share: wrap(place),
    position,
    worst: positionAt(lossSeconds, true),
    change,
    ahead: neighbour(1),
    behind: neighbour(-1),
  };
}
