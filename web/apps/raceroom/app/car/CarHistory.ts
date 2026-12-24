import type { RaceRoomSample } from '../telemetry/channels.gen';
import type { FocusFrame, SlowFrame } from '../telemetry/contracts';

/** What is kept of the car, once a second. All of them have one value for each sample. */
export const CHANNELS = [
  ...(['Inner', 'Middle', 'Outer'] as const).flatMap(
    (part) =>
      [`tyreTempFl${part}`, `tyreTempFr${part}`, `tyreTempRl${part}`, `tyreTempRr${part}`] as const,
  ),
  'tyrePressureFl',
  'tyrePressureFr',
  'tyrePressureRl',
  'tyrePressureRr',
  'tyreWearFl',
  'tyreWearFr',
  'tyreWearRl',
  'tyreWearRr',
  'tyreGripFl',
  'tyreGripFr',
  'tyreGripRl',
  'tyreGripRr',
  'tyreDirtFl',
  'tyreDirtFr',
  'tyreDirtRl',
  'tyreDirtRr',
  'tyreFlatspotFl',
  'tyreFlatspotFr',
  'tyreFlatspotRl',
  'tyreFlatspotRr',
  'brakeTempFl',
  'brakeTempFr',
  'brakeTempRl',
  'brakeTempRr',
  // The hardest braking since the sample before. Once a second alone would miss most of them.
  'brakePressureFl',
  'brakePressureFr',
  'brakePressureRl',
  'brakePressureRr',
  'fuelLeft',
  'engineTempCelsius',
  'engineOilTempCelsius',
  'engineOilPressureKpa',
  'fuelPressureKpa',
  'turboPressureBar',
  'batteryStateOfChargePercent',
  'virtualEnergyLeftMj',
  'damageEngine',
  'damageTransmission',
  'damageAerodynamics',
  'damageSuspension',
  'incidentPoints',
  'maxIncidentPoints',
  'absSetting',
  'tractionControlSetting',
  'brakeBias',
  'engineMapSetting',
  'engineBrakeSetting',
  'pushToPassAmountLeft',
  'drsActivationsLeft',
  // Which compound is on, because each has a working range of its own.
  'tyreSubtypeFront',
  'tyreSubtypeRear',
] as const satisfies readonly (keyof RaceRoomSample)[];

/** These come and go between two samples, so it is the highest since the one before that counts. */
export const HIGHEST: readonly CarChannel[] = CHANNELS.filter((name) =>
  /^(brakeTemp|brakePressure|turboPressure)/.test(name),
);

export type CarChannel = (typeof CHANNELS)[number];

/** In the order of the samples: front left, front right, rear left, rear right. */
export const CORNERS = ['Fl', 'Fr', 'Rl', 'Rr'] as const;
export type Corner = (typeof CORNERS)[number];

/**
 * How the car has been since somebody began to follow it.
 *
 * The lists only grow, so a new sample gives a new object around the same lists. Read no further than
 * `count`.
 */
export interface CarSamples {
  readonly count: number;
  /** Where each was taken: 4.5 is half way round lap 4. */
  readonly laps: readonly number[];
  /** NaN where nothing was reported. */
  readonly channels: Readonly<Record<CarChannel, readonly number[]>>;
  /** The samples that are the first after new tyres or more fuel. */
  readonly services: readonly number[];
}

export const NOTHING: CarSamples = {
  count: 0,
  laps: [],
  channels: Object.fromEntries(CHANNELS.map((name) => [name, []])) as unknown as Record<
    CarChannel,
    readonly number[]
  >,
  services: [],
};

/** So close to the line, the lap counter and the place do not change in the same sample. */
const NEAR_LINE = 0.03;
const LAST_OF_LAP = 1 - 1e-6;
/** Further back than a car reverses, so it was moved. */
const MOVED_BACK = 0.05;
/** A tyre never gets this much less worn, and the tank never this much fuller, on the track. */
const NEW_TYRE = 0.02;
const REFUELLED_LITERS = 1;

const WEAR = CORNERS.map((corner) => `tyreWear${corner}` as const);
const PRESSURE = CORNERS.map((corner) => `brakePressure${corner}` as const);

const numeric = (value: number | null | undefined) => value ?? Number.NaN;

/** The higher of the two that are known. */
export const higher = (one: number, other: number) =>
  Number.isNaN(one) || other > one ? other : one;

const NO_BRAKING: { readonly lapNumber: number; readonly pressures: readonly number[] } = {
  lapNumber: Number.NaN,
  pressures: [NaN, NaN, NaN, NaN],
};

/** Collects the samples of one car. It is kept while somebody else is followed, with a hole in it. */
export class CarHistory {
  private laps: number[] = [];
  private channels = lists();
  private services: number[] = [];
  private view: CarSamples = NOTHING;
  private lastTime = -Infinity;
  private lastCaptured: string | null = null;
  private interrupted = false;
  private hardest = NO_BRAKING;

  get samples(): CarSamples {
    return this.view;
  }

  /** Braking comes and goes between two samples. */
  brake({ lapNumber, brakePressureKiloNewtons: pressures }: FocusFrame): void {
    if (lapNumber !== this.hardest.lapNumber) {
      // Braked on the way to the line, so it belongs to the lap that has ended.
      const last = this.laps.length - 1;
      if (Math.floor(this.laps[last]!) === this.hardest.lapNumber) {
        this.addBraking(last);
      }

      this.hardest = { ...NO_BRAKING, lapNumber };
    }

    this.hardest = {
      lapNumber,
      pressures: this.hardest.pressures.map((most, wheel) =>
        higher(most, numeric(pressures[wheel])),
      ),
    };
  }

  push({ sample, capturedAtUtc }: Pick<SlowFrame, 'sample' | 'capturedAtUtc'>): void {
    const { simulationTime = 0, lapNumber, trackPositionFraction: place } = sample;
    if (capturedAtUtc === this.lastCaptured) {
      return;
    }

    this.lastCaptured = capturedAtUtc;
    if (simulationTime < this.lastTime) {
      // Another run.
      this.forgetFrom(-Infinity);
    }

    this.lastTime = simulationTime;
    if (lapNumber === undefined || place == null) {
      return;
    }

    // On the line itself it is still on this lap.
    const lap = lapNumber + Math.min(place, LAST_OF_LAP);
    const last = this.laps.at(-1);
    const atLine = place < NEAR_LINE || place > 1 - NEAR_LINE;
    if (atLine && last !== undefined && (lap < last || lap > last + 0.5)) {
      return;
    }

    if (last !== undefined && lap < last - MOVED_BACK) {
      // On the same lap it was moved to the pits, or went over the line for the first time. What it
      // had driven of that lap is not part of one. On an earlier lap it is another run.
      this.forgetFrom(lapNumber < Math.floor(last) ? -Infinity : lap);
    }

    if (this.isServiced(sample)) {
      this.services.push(this.laps.length);
    }

    this.interrupted = false;
    this.laps.push(lap);
    for (const name of CHANNELS) {
      this.channels[name].push(numeric(sample[name]));
    }
    this.addBraking(this.laps.length - 1);
    this.hardest = NO_BRAKING;
    this.tell();
  }

  /** Nothing is known from here to the next sample. */
  interrupt(): void {
    this.hardest = NO_BRAKING;
    if (this.laps.length === 0 || this.interrupted) {
      return;
    }

    this.interrupted = true;
    this.laps.push(this.laps.at(-1)!);
    CHANNELS.forEach((name) => this.channels[name].push(Number.NaN));
    this.tell();
  }

  private addBraking(at: number): void {
    PRESSURE.forEach((name, wheel) => {
      const values = this.channels[name];
      values[at] = higher(values[at]!, this.hardest.pressures[wheel]!);
    });
  }

  private isServiced(sample: RaceRoomSample): boolean {
    return (
      WEAR.some((name) => numeric(sample[name]) < lastKnown(this.channels[name]) - NEW_TYRE) ||
      numeric(sample.fuelLeft) > lastKnown(this.channels.fuelLeft) + REFUELLED_LITERS
    );
  }

  /** In new lists, because somebody can still be reading the old ones. */
  private forgetFrom(lap: number): void {
    const first = this.laps.findIndex((at) => at >= lap);
    const count = first < 0 ? this.laps.length : first;
    this.laps = this.laps.slice(0, count);
    this.channels = Object.fromEntries(
      CHANNELS.map((name) => [name, this.channels[name].slice(0, count)]),
    ) as Record<CarChannel, number[]>;
    this.services = this.services.filter((at) => at < count);
    this.hardest = NO_BRAKING;
  }

  private tell(): void {
    this.view = {
      count: this.laps.length,
      laps: this.laps,
      channels: this.channels,
      services: this.services,
    };
  }
}

const lists = () =>
  Object.fromEntries(CHANNELS.map((name) => [name, [] as number[]])) as Record<
    CarChannel,
    number[]
  >;

/** The last value that was reported, or NaN. */
export function lastKnown(values: readonly number[], count = values.length): number {
  for (let i = count - 1; i >= 0; i--) {
    if (!Number.isNaN(values[i])) {
      return values[i]!;
    }
  }

  return Number.NaN;
}

/** Whether it was ever reported. */
export const isKnown = ({ channels, count }: CarSamples, name: CarChannel): boolean =>
  !Number.isNaN(lastKnown(channels[name], count));

/** The value of a setting before the last time it was changed, and the lap that happened on. */
export function lastChange(
  { laps, channels, count }: CarSamples,
  name: CarChannel,
): { readonly from: number; readonly lap: number } | null {
  const values = channels[name];
  const now = lastKnown(values, count);
  for (let i = count - 1, after = count - 1; i >= 0; i--) {
    if (Number.isNaN(values[i])) {
      continue;
    }

    if (values[i] !== now) {
      return { from: values[i]!, lap: Math.floor(laps[after]!) };
    }

    after = i;
  }

  return null;
}

/** With less than this of a lap driven, it cannot be compared with the whole ones. */
export const ENOUGH_OF_LAP = 0.5;

/** One number for each lap, in steps, as one point for each end of the step. */
export function ofLaps(
  { laps, count }: CarSamples,
  values: readonly number[],
  which: 'highest' | 'average',
  /** Whether the last lap is left out when little of it was driven. Live it is the one to follow. */
  isOver = false,
): { readonly laps: readonly number[]; readonly values: readonly number[] } {
  const driven = new Map<number, number[]>();
  for (let i = 0; i < count; i++) {
    const lap = Math.floor(laps[i]!);
    if (!Number.isNaN(values[i])) {
      const all = driven.get(lap);
      if (all === undefined) {
        driven.set(lap, [values[i]!]);
      } else {
        all.push(values[i]!);
      }
    }
  }

  const now = laps[count - 1] ?? 0;
  if (isOver && now % 1 < ENOUGH_OF_LAP) {
    driven.delete(Math.floor(now));
  }

  const numbers = [...driven].map(
    ([lap, all]) =>
      [
        lap,
        which === 'highest'
          ? Math.max(...all)
          : all.reduce((sum, value) => sum + value, 0) / all.length,
      ] as const,
  );
  const steps = numbers.flatMap(([lap, value], i, all) => [
    // A lap that is missing leaves a hole.
    ...(i > 0 && all[i - 1]![0] !== lap - 1 ? [[lap, Number.NaN] as const] : []),
    [lap, value] as const,
    [Math.min(lap + 1, now), value] as const,
  ]);

  return { laps: steps.map(([lap]) => lap), values: steps.map(([, value]) => value) };
}

/** The number of the chosen lap, or else of the last that has one. */
export function lastStep(
  { laps, values }: { readonly laps: readonly number[]; readonly values: readonly number[] },
  chosen?: number,
): number {
  return chosen === undefined || laps.at(-2) === chosen
    ? (values.at(-1) ?? Number.NaN)
    : Number.NaN;
}

/** Over this many laps, so that it is about how the car is driven now. */
const RATE_LAPS = 5;
/** Less than this says too little. */
const LEAST_LAPS = 1;

/** How much a value changes in a lap, since the last stop. Null when there is too little to say. */
export function changePerLap(
  { laps, count, services }: CarSamples,
  values: readonly number[],
): number | null {
  const now = laps[count - 1];
  if (now === undefined || Number.isNaN(values[count - 1])) {
    return null;
  }

  let from = count - 1;
  for (let i = count - 1; i >= (services.at(-1) ?? 0) && laps[i]! >= now - RATE_LAPS; i--) {
    if (!Number.isNaN(values[i])) {
      from = i;
    }
  }

  const driven = now - laps[from]!;
  return driven < LEAST_LAPS ? null : (values[count - 1]! - values[from]!) / driven;
}
