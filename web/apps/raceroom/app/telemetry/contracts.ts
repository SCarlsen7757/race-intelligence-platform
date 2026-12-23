/**
 * What the RaceRoom collector sends inside a car frame, plus the driver and time from the message
 * around it.
 *
 * Written by hand, against `RaceRoomLivePayloads.cs`. `RaceRoomLiveProjectionTests` on the C# side
 * checks the names. The slow frame's sample is generated from the channel manifest instead.
 */
import type { RaceRoomSample } from './channels.gen';

/** Wheel order on every per-wheel array crossing the wire. */
export const WHEELS = ['FL', 'FR', 'RL', 'RR'] as const;

/**
 * The band a simulator says a temperature belongs in.
 *
 * Its own type because two different readings want it — tyre tread and brake discs — and an
 * operating window is one idea. A reader who has learned it in one place should not have to learn it
 * again in the other, and a chart that draws the band can take either. It arrives on
 * {@link SlowFrame} as an {@link OperatingWindowRow} per corner; this is the shape a chart
 * reads it in once a corner has been picked out.
 *
 * **Every bound is optional and absent means the simulator named no band.** Draw nothing in that
 * case. A window invented from a nominal value is worse than no window: it tells an engineer their
 * tyres are cold with the same confidence the simulator would have used to tell them the truth.
 */
export interface OperatingWindow {
  /** Where the simulator says this compound or pad wants to be. */
  optimal?: number | null;
  /** Below this, the simulator considers it cold. */
  cold?: number | null;
  /** Above this, the simulator considers it overheating. */
  hot?: number | null;
}

/**
 * One tyre's temperatures across the tread. Celsius.
 *
 * Three readings rather than one because the spread across the tread is the question a temperature
 * is usually being asked: **inner against outer is the camber and pressure story**, and a front left
 * twenty degrees hotter on its inner shoulder is a setup that is wrong in a nameable way. The middle
 * reading alone — which is all this wire used to carry — says only "warm".
 *
 * **The window used to be here and is not any more.** It never changed between frames, so sending
 * it per tyre per frame was five constants riding a 1 Hz message; it comes on
 * {@link SlowFrame} now, keyed by compound, which is also what makes it stay correct across a
 * stop onto a different tyre.
 *
 * A null shoulder is a hole in the chart, never a zero.
 */
export interface TreadTemperatures {
  inner?: number | null;
  middle?: number | null;
  outer?: number | null;
}

/** The rich channels, for a driver whose own machine is publishing. Per-wheel arrays are FL, FR, RL, RR. */
export interface FocusFrame {
  driverKey: string;
  capturedAtUtc: string;
  simulationTime: number;
  lapNumber: number;
  sector: number;
  trackPositionFraction?: number | null;
  speedMetersPerSecond: number;
  throttle?: number | null;
  brake?: number | null;
  absSetting?: number | null;
  absActive?: boolean | null;
  tractionControlSetting?: number | null;
  tractionControlActive?: boolean | null;
  brakeBias?: number | null;
  /**
   * Absent on a simulator that does not report a clutch, and on any collector older than the
   * schema version that added it. Not zero — an unreported clutch is not a released one.
   */
  clutch?: number | null;
  steering: number;
  gear?: number | null;
  engineRpm: number;
  fuelLeftLiters: number;
  /**
   * Kilonewtons at each corner, FL/FR/RL/RR.
   *
   * On the fast frame, beside the pedal that caused it — the two share a sample index, which is what
   * makes "what the driver asked for against what arrived at the corner" a comparison rather than
   * two traces sampled at unrelated moments. A null is unreported, never zero: a corner drawn at
   * zero reads as a brake that did nothing.
   */
  brakePressureKiloNewtons: (number | null)[];
}

/**
 * The focused driver's tyre channels, at roughly 1 Hz.
 *
 * These used to ride `FocusFrame` at the collector's full poll rate and were the majority of
 * it — twelve values a corner, sixty times a second, for readings the store then thinned straight
 * back to about this rate. The decimation was right and was simply happening three processes too
 * late; the wire does it now.
 *
 * Shares its cadence with {@link SlowFrame}, and stays a separate channel: a tyre is read
 * across a stint where damage is read the moment it happens, and the two want different tiles.
 */
export interface StintFrame {
  driverKey: string;
  capturedAtUtc: string;
  tyrePressureKpa: (number | null)[];
  tyreWear: (number | null)[];
  tyreTemperatureCelsius: TreadTemperatures[];
}

/**
 * The low-rate channel: every slow-moving channel for the focused driver, typed.
 *
 * Roughly 1 Hz by design. It used to be an opaque JSON string the store parsed once a frame, with a
 * hand-written mirror of the document's shape that nothing checked and a warning attached that the
 * simulator's `-1` sentinels were untranslated — so a panel that trusted a number reported a brake
 * at minus one degree. The channels are named and nullable now, and the connector turned every
 * sentinel into a `null` before the sample left the collector.
 *
 * **The sample is sent whole.** At 1 Hz, with nulls omitted, that costs a few hundred bytes and
 * removes the judgement about which channels count as slow — a judgement that failed silently when
 * it was made wrong.
 */
export interface SlowFrame {
  driverKey: string;
  capturedAtUtc: string;
  sample: RaceRoomSample;
  /** The tyre and brake bands in force, one per corner. Constant for a compound, hence not on the sample. */
  operatingWindows: OperatingWindowRow[];
}

/**
 * One corner's tyre and brake temperature band, keyed by the compound it belongs to.
 *
 * **These are constants**, which is why they are not on a sample: measured over one recorded
 * session the six bounds had exactly one distinct value each against 119,146 for the reading they
 * bound. They are keyed by compound because the one thing that moves them is fitting a different
 * tyre, so a stop that switches compound gets its own row rather than rewriting the earlier stint's.
 *
 * `corner` is `0..3` — FL, FR, RL, RR, the same order as every per-wheel array on this wire.
 */
export interface OperatingWindowRow {
  corner: number;
  compound?: number;
  tyreOptimalCelsius?: number;
  tyreColdCelsius?: number;
  tyreHotCelsius?: number;
  brakeOptimalCelsius?: number;
  brakeColdCelsius?: number;
  brakeHotCelsius?: number;
}
