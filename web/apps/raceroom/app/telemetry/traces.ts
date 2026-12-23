import { TRACE_CAPACITY, TraceBuffer } from '@race-intelligence/shared/live/traceBuffer.ts';
import type { RaceRoomSample } from './channels.gen';

/**
 * How many decimated samples the tyre traces keep, and how far apart they are taken.
 *
 * A tyre asks a different question from a pedal. Throttle and brake are read a corner at a time, so
 * a minute of samples at full rate is the right window; pressure, wear and temperature move over a
 * stint, and sixty seconds of them is a flat line that says nothing. Sampling once a second and
 * keeping 900 slots gives the requested rolling fifteen-minute stint window.
 *
 * The decimation itself is no longer done here. It used to be — sixty samples a second arrived and
 * fifty-nine were dropped — which was the right thinning happening three processes too late, after
 * the hub had serialised them and the socket had carried them. The publisher sends the stint frame
 * at about this rate now, so one arrival is one sample.
 */
export const TYRE_TRACE_CAPACITY = 900;

/** One per-wheel channel over time, in the wire's wheel order — FL, FR, RL, RR. */
export type WheelTraces = readonly [TraceBuffer, TraceBuffer, TraceBuffer, TraceBuffer];

/**
 * The slow channels this dashboard plots, kept on the tyre rings' slower sample index.
 *
 * They arrive at roughly 1 Hz on their own channel, which is the same cadence the tyre rings
 * decimate to, so they share a capacity and a window rather than inventing a third timebase.
 *
 * Held by the store rather than by the panels that draw them. They used to live in a ref inside
 * `BrakePanel`, which worked and was the only such exception on screen — every other channel is a
 * ring the store owns.
 */
export interface SlowTraces {
  // Per-wheel channels, FL/FR/RL/RR.
  brakeTemperatureCelsius: WheelTraces;
  tyreGrip: WheelTraces;
  tyreLoadNewtons: WheelTraces;
  tyreDirt: WheelTraces;

  // Scalars — car health and energy, which move over a stint rather than through a corner.
  engineTempCelsius: TraceBuffer;
  engineOilTempCelsius: TraceBuffer;
  engineOilPressureKpa: TraceBuffer;
  fuelPressureKpa: TraceBuffer;
  turboPressureBar: TraceBuffer;
  batteryStateOfChargePercent: TraceBuffer;
  virtualEnergyLeftMj: TraceBuffer;
}

/**
 * The tyre channels over a stint, sampled at {@link TYRE_SAMPLE_INTERVAL_MS}.
 *
 * Held apart from the input traces rather than alongside them because the two share no sample
 * index: plotting a 1 Hz series against a 60 Hz one on the same x axis would put a tyre reading
 * sixty times further back than it belongs.
 */
export interface TyreTraces {
  pressureKpa: WheelTraces;
  wear: WheelTraces;
  temperatureCelsius: WheelTraces;
}

/** The traces the wall plots for one driver. */
export interface FocusTraces {
  /** Input channels, one sample per focus frame, all sharing one sample index. */
  throttle: TraceBuffer;
  brake: TraceBuffer;
  clutch: TraceBuffer;
  steering: TraceBuffer;
  speed: TraceBuffer;
  gear: TraceBuffer;
  engineRpm: TraceBuffer;
  /**
   * Whether the car's assists were intervening, as 1, 0, or NaN for a simulator that stays quiet.
   *
   * Three states rather than two, and the third is what makes the trace honest. A flat line along
   * the bottom says the assist was watched and did nothing; a gap says nobody asked. Collapsing
   * those into a single falsy value would let a simulator that never reports ABS look exactly like
   * a lap where it never engaged, which is the difference the chart exists to show.
   */
  absActive: TraceBuffer;
  tractionControlActive: TraceBuffer;
  /**
   * Brake pressure at each corner, on the input channels' sample index rather than the tyres'.
   *
   * Here because it moves at pedal rate: it rises and falls inside one braking event, so a sample a
   * second is one or two readings of a corner. Sharing the index with `brake` is also what makes
   * pedal-against-pressure a comparison — the two are the same instant, which they were not while
   * pressure rode the once-a-second slow channel.
   */
  brakePressureKiloNewtons: WheelTraces;
  /** Tyre channels, on their own slower sample index. */
  tyres: TyreTraces;
  /** Slow channels, sharing the tyre rings' cadence — see {@link SlowTraces}. */
  slow: SlowTraces;
}

/**
 * Four rings in wheel order, at whichever capacity the channel's rate calls for.
 *
 * Defaults to the stint window, because most per-wheel channels are read over one. Brake pressure is
 * the exception and passes the input capacity: it belongs on the pedals' index, and a ring sized for
 * fifteen minutes would hold about four seconds of it.
 */
function wheelTraces(capacity: number = TYRE_TRACE_CAPACITY): WheelTraces {
  return [
    new TraceBuffer(capacity),
    new TraceBuffer(capacity),
    new TraceBuffer(capacity),
    new TraceBuffer(capacity),
  ];
}

function slowTraces(): SlowTraces {
  return {
    brakeTemperatureCelsius: wheelTraces(),
    tyreGrip: wheelTraces(),
    tyreLoadNewtons: wheelTraces(),
    tyreDirt: wheelTraces(),
    engineTempCelsius: new TraceBuffer(TYRE_TRACE_CAPACITY),
    engineOilTempCelsius: new TraceBuffer(TYRE_TRACE_CAPACITY),
    engineOilPressureKpa: new TraceBuffer(TYRE_TRACE_CAPACITY),
    fuelPressureKpa: new TraceBuffer(TYRE_TRACE_CAPACITY),
    turboPressureBar: new TraceBuffer(TYRE_TRACE_CAPACITY),
    batteryStateOfChargePercent: new TraceBuffer(TYRE_TRACE_CAPACITY),
    virtualEnergyLeftMj: new TraceBuffer(TYRE_TRACE_CAPACITY),
  };
}

export function newTraces(): FocusTraces {
  return {
    throttle: new TraceBuffer(),
    brake: new TraceBuffer(),
    clutch: new TraceBuffer(),
    steering: new TraceBuffer(),
    speed: new TraceBuffer(),
    gear: new TraceBuffer(),
    engineRpm: new TraceBuffer(),
    absActive: new TraceBuffer(),
    tractionControlActive: new TraceBuffer(),
    brakePressureKiloNewtons: wheelTraces(TRACE_CAPACITY),
    tyres: {
      pressureKpa: wheelTraces(),
      wear: wheelTraces(),
      temperatureCelsius: wheelTraces(),
    },
    slow: slowTraces(),
  };
}

/**
 * Marks a hole in every channel, so that no chart draws a line through an outage.
 *
 * Found by walking the object rather than from a list, because a channel missing from a list would
 * be bridged without anybody noticing.
 */
export function pushGap(traces: object): void {
  for (const value of Object.values(traces) as (TraceBuffer | object)[]) {
    if (value instanceof TraceBuffer) {
      value.push(Number.NaN);
    } else {
      pushGap(value);
    }
  }
}

/**
 * Every per-wheel slow channel, paired with the four field names one per corner.
 *
 * Field names rather than reader functions, because every channel is four flat fields. That keeps
 * the push loop one loop.
 */
export const SLOW_WHEEL_CHANNELS = [
  ['brakeTemperatureCelsius', ['brakeTempFl', 'brakeTempFr', 'brakeTempRl', 'brakeTempRr']],
  ['tyreGrip', ['tyreGripFl', 'tyreGripFr', 'tyreGripRl', 'tyreGripRr']],
  [
    'tyreLoadNewtons',
    ['tyreLoadNewtonsFl', 'tyreLoadNewtonsFr', 'tyreLoadNewtonsRl', 'tyreLoadNewtonsRr'],
  ],
  ['tyreDirt', ['tyreDirtFl', 'tyreDirtFr', 'tyreDirtRl', 'tyreDirtRr']],
] as const satisfies readonly (readonly [
  keyof SlowTraces,
  readonly [keyof RaceRoomSample, keyof RaceRoomSample, keyof RaceRoomSample, keyof RaceRoomSample],
])[];

/** Every scalar slow channel. Ring name and field name are the same, and that is worth keeping. */
export const SLOW_SCALAR_CHANNELS = [
  'engineTempCelsius',
  'engineOilTempCelsius',
  'engineOilPressureKpa',
  'fuelPressureKpa',
  'turboPressureBar',
  'batteryStateOfChargePercent',
  'virtualEnergyLeftMj',
] as const satisfies readonly (keyof SlowTraces & keyof RaceRoomSample)[];
