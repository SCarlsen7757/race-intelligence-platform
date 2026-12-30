import type {
  CarFrameMessage,
  LapHistoryMessage,
} from '@race-intelligence/shared/live/contracts.ts';
import { LiveStore } from '@race-intelligence/shared/live/store.ts';
import type { Happening } from '@race-intelligence/shared/race/RaceBook.ts';
import type { RaceRoomSample } from './channels.gen';
import type { FocusFrame, SlowFrame } from './contracts';
import { CarHistory } from '../car/CarHistory';
import { LapRecorder } from '../laps/LapRecorder';

/** What one completed lap cost, for the fuel and the list of laps. */
export interface LapSummary {
  lapNumber: number;
  /** Fuel in the tank as the lap ended, or null where the frame never reported it. */
  fuelLeftLiters: number | null;
  /** Litres burned over this lap, or null on the first lap seen — there is nothing to subtract. */
  fuelUsedLiters: number | null;
  /** How much of each tyre was gone as the lap ended, 0 to 1. Null where it was not seen. */
  tyreWear: readonly (number | null)[] | null;
  lapTimeMs: number | null;
  /** Whether the simulator refused the lap. Undefined is unknown, never invalid. */
  valid?: boolean;
}

/** Far more than a race has, and few enough to look through. */
export const MOST_HAPPENINGS = 200;

/** The flags that say something for as long as they are out. */
export const STANDING_FLAGS = [
  ['flagYellow', 'Yellow flag'],
  ['flagBlue', 'Blue flag'],
  ['flagBlack', 'Black flag'],
  ['flagWhite', 'White flag'],
  ['flagCheckered', 'Chequered flag'],
  ['flagBlackAndWhite', 'Black and white flag'],
] as const satisfies readonly (readonly [keyof RaceRoomSample, string])[];

/**
 * What has happened when a value goes up. Flags are counts, and push to pass is 0 or 1.
 *
 * Yellow and the finish are known from the timing, for everybody. DRS is used on every lap.
 */
const HAPPENS = [
  ['flagBlue', 'flag', 'Blue flag'],
  ['flagBlack', 'flag', 'Black flag'],
  ['flagWhite', 'flag', 'White flag'],
  ['flagBlackAndWhite', 'flag', 'Black and white flag'],
  ['pushToPassEngaged', 'push-to-pass', 'Push to pass'],
  ['incidentPoints', 'incident', 'Incident points'],
] as const satisfies readonly (readonly [keyof RaceRoomSample, kind: string, what: string])[];

/** FL, FR, RL, RR. */
const wearOf = (sample: RaceRoomSample): readonly (number | null)[] =>
  [sample.tyreWearFl, sample.tyreWearFr, sample.tyreWearRl, sample.tyreWearRr].map(
    (wear) => wear ?? null,
  );

/** One slow frame, as a panel reads it. */
export interface SlowSnapshot {
  /** The message as it arrived, still carrying its capture time. */
  message: SlowFrame;
}

/** The newest there is of one followed driver. Plain fields: none of this goes through React. */
interface DriverFocus {
  frame: FocusFrame | null;
  /** The lap being driven, or null before the first frame names one. */
  lapNumber: number | null;
  /**
   * Fuel on the last frame seen, so a lap can be closed with the reading it ended on.
   *
   * The frame that reports the new lap number is already into the next lap, so its fuel belongs to
   * that lap and not the one just finished. This holds the previous one.
   */
  lastFuelLeftLiters: number;
}

/**
 * RaceRoom's telemetry for the followed cars, on top of what every dashboard shows.
 *
 * Frames come at two rates: pedals and speed 60 times a second, and everything about once.
 */
export class RaceRoomStore extends LiveStore {
  private readonly focus = new Map<string, DriverFocus>();

  // Replaced rather than mutated: useSyncExternalStore compares snapshots by identity, and a
  // mutated record would never look changed.
  private slowFrames: Readonly<Record<string, SlowSnapshot>> = {};

  /**
   * Fuel in the tank as each lap ended, per driver, per lap number.
   *
   * Captured off the focus stream, which is the only place fuel is reported, but consumed by a
   * lap-rate summary — so it lives here as a plain field rather than in React, and only the summary
   * it feeds is state.
   */
  private readonly fuelByLap = new Map<string, Map<number, number>>();
  private readonly tyreWearByLap = new Map<string, Map<number, readonly (number | null)[]>>();

  /** Kept when another driver is followed, so that going back does not lose the best lap. */
  private readonly recorders = new Map<string, LapRecorder>();
  private readonly cars = new Map<string, CarHistory>();

  /**
   * Per-lap derived numbers, per driver.
   *
   * React state, and the one part of this that is: tens of values changing once a lap is exactly
   * what React is cheap for, and a fuel chart wanting a re-render per lap is a re-render per lap.
   * Replaced rather than mutated, because `useSyncExternalStore` compares by identity.
   */
  private lapSummaries: Readonly<Record<string, readonly LapSummary[]>> = {};

  /** What the timing does not know has happened to each driver, in that order. */
  private happenings: Readonly<Record<string, readonly Happening[]>> = {};

  /** What a new value is compared with, so that a flag that stays out is not news every second. */
  private readonly lastValues = new Map<string, Map<string, number>>();

  getSlowFrames = (): Readonly<Record<string, SlowSnapshot>> => this.slowFrames;
  getLapSummaries = (): Readonly<Record<string, readonly LapSummary[]>> => this.lapSummaries;
  getHappenings = (): Readonly<Record<string, readonly Happening[]>> => this.happenings;

  /**
   * One driver's latest focus frame, or null before the first has arrived.
   *
   * Read from a paint loop, never from a render — see the class remarks. Returns null rather than
   * throwing for a driver nobody is following, because a panel can outlive its subscription by a
   * frame while React catches up with the URL.
   */
  frameFor(driverKey: string): FocusFrame | null {
    return this.focus.get(driverKey)?.frame ?? null;
  }

  override lapsFor(driverKey: string): LapRecorder {
    let recorder = this.recorders.get(driverKey);
    if (recorder === undefined) {
      recorder = new LapRecorder();
      this.recorders.set(driverKey, recorder);
    }

    return recorder;
  }

  /** How the car has been since it was first followed. */
  carFor(driverKey: string): CarHistory {
    let car = this.cars.get(driverKey);
    if (car === undefined) {
      car = new CarHistory();
      this.cars.set(driverKey, car);
    }

    return car;
  }

  /** A held value would be presented as the current one, so what was newest is not any more. */
  override interruptFocus(): void {
    for (const entry of this.focus.values()) {
      entry.frame = null;
      // If the lap ends before the next frame, nobody saw with how much.
      entry.lapNumber = null;
    }

    this.cars.forEach((car) => car.interrupt());
    this.recorders.forEach((recorder) => recorder.interrupt());
    super.interruptFocus();
  }

  /** Clears everything about the followed drivers, on leaving a room. */
  override resetFocus(): void {
    this.focus.clear();
    this.fuelByLap.clear();
    this.tyreWearByLap.clear();
    this.recorders.clear();
    this.cars.clear();
    // With the counts, or the next session's first flag would be compared with this one's.
    this.lastValues.clear();
    const hadHappenings = Object.keys(this.happenings).length > 0;
    this.happenings = {};

    super.resetFocus();

    if (hadHappenings) {
      this.emit();
    }
  }

  override dropLapHistory(driverKey: string): void {
    const summaries = { ...this.lapSummaries };
    delete summaries[driverKey];
    this.lapSummaries = summaries;

    super.dropLapHistory(driverKey);
  }

  override resetLapHistory(): void {
    this.lapSummaries = {};
    super.resetLapHistory();
  }

  protected override keepOnly(driverKeys: ReadonlySet<string>): boolean {
    for (const driverKey of [...this.focus.keys()]) {
      if (!driverKeys.has(driverKey)) {
        this.focus.delete(driverKey);
        this.recorders.get(driverKey)?.stop();
      }
    }

    // Its slow frames can come before the first fast one.
    for (const [driverKey, car] of this.cars) {
      if (!driverKeys.has(driverKey)) {
        car.interrupt();
      }
    }

    // What they had when they were last followed says nothing about when it went up.
    for (const driverKey of this.lastValues.keys()) {
      if (!driverKeys.has(driverKey)) {
        this.lastValues.delete(driverKey);
      }
    }

    const kept = Object.entries(this.slowFrames).filter(([driverKey]) => driverKeys.has(driverKey));
    const droppedSlow = kept.length !== Object.keys(this.slowFrames).length;
    if (droppedSlow) {
      this.slowFrames = Object.fromEntries(kept);
    }

    return droppedSlow;
  }

  /** A slow frame is a snapshot with an age: held through an outage, it would claim to be current. */
  protected override forgetVisible(): boolean {
    const hadSlow = Object.keys(this.slowFrames).length > 0;
    if (hadSlow) {
      this.slowFrames = {};
    }

    return hadSlow;
  }

  /** Reads a car frame's payload as the shape the RaceRoom collector sends at that rate. */
  protected override applyCar(message: CarFrameMessage): void {
    const { driverKey, capturedAtUtc, sessionSeconds, rate, payload } = message;
    const frame = { ...(payload as object), driverKey, capturedAtUtc };

    switch (rate) {
      case 'Fast':
        this.applyFocus(frame as FocusFrame);
        break;

      case 'Slow':
        this.applySlowFrame(frame as SlowFrame, sessionSeconds);
        break;
    }
  }

  protected override applyOldCar({ rate, sessionSeconds, payload }: CarFrameMessage): void {
    if (rate === 'Slow') {
      this.noteClock((payload as SlowFrame).clock ?? null, sessionSeconds);
    }
  }

  /**
   * Turns one driver's lap history into the per-lap numbers that the fuel and the list of laps show.
   *
   * Fuel per lap is a subtraction between consecutive lap-end readings, which is why it is derived
   * here rather than sampled: the wire reports what is in the tank, and what a race engineer asks is
   * what went out of it. The first lap seen has nothing to subtract from and reports null rather
   * than a full tank's worth of consumption.
   *
   * Lap history is a full snapshot per driver rather than a delta — `contracts.ts` is explicit — so
   * this recomputes from it rather than accumulating, and cannot drift out of step with it.
   */
  protected override applyLapHistory(message: LapHistoryMessage): void {
    this.lapsFor(message.driverKey).settle(message.laps);
    this.summarise(message);
  }

  private summarise(message: LapHistoryMessage): void {
    const fuelAtLapEnd = this.fuelByLap.get(message.driverKey);
    const wearAtLapEnd = this.tyreWearByLap.get(message.driverKey);

    const summaries: LapSummary[] = message.laps.map((record) => {
      const fuelLeftLiters = fuelAtLapEnd?.get(record.lapNumber) ?? null;
      const previous = fuelAtLapEnd?.get(record.lapNumber - 1) ?? null;

      return {
        lapNumber: record.lapNumber,
        fuelLeftLiters,
        // Only where both ends are known. A refuelling stop makes this negative, which is correct:
        // the tank did gain fuel, and hiding it would leave a stint's consumption looking wrong.
        fuelUsedLiters:
          fuelLeftLiters !== null && previous !== null ? previous - fuelLeftLiters : null,
        tyreWear: wearAtLapEnd?.get(record.lapNumber) ?? null,
        lapTimeMs: record.lapTimeMs ?? null,
        ...(record.valid === null || record.valid === undefined ? {} : { valid: record.valid }),
      };
    });

    this.lapSummaries = { ...this.lapSummaries, [message.driverKey]: summaries };
  }

  private ensureFocus(driverKey: string): DriverFocus {
    let entry = this.focus.get(driverKey);
    if (entry === undefined) {
      entry = {
        frame: null,
        lapNumber: null,
        lastFuelLeftLiters: Number.NaN,
      };

      this.focus.set(driverKey, entry);
    }

    return entry;
  }

  private applyFocus(frame: FocusFrame): void {
    const entry = this.ensureFocus(frame.driverKey);

    entry.frame = frame;
    this.closeLap(entry, frame);
    this.lapsFor(frame.driverKey).push(frame);
    this.carFor(frame.driverKey).brake(frame);
  }

  /** Writes down fuel and tyres when the lap counter moves. */
  private closeLap(entry: DriverFocus, { driverKey, lapNumber, fuelLeftLiters }: FocusFrame): void {
    if (entry.lapNumber !== null && entry.lapNumber !== lapNumber) {
      const sample = this.slowFrames[driverKey]?.message.sample;
      // One that comes late, or not at all, has the tyres of another lap.
      if (sample?.lapNumber === entry.lapNumber) {
        const byLap =
          this.tyreWearByLap.get(driverKey) ?? new Map<number, readonly (number | null)[]>();
        this.tyreWearByLap.set(driverKey, byLap.set(entry.lapNumber, wearOf(sample)));
      }

      if (Number.isFinite(entry.lastFuelLeftLiters)) {
        this.recordLapFuel(driverKey, entry.lapNumber, entry.lastFuelLeftLiters);
      }
    }

    entry.lapNumber = lapNumber;
    entry.lastFuelLeftLiters = fuelLeftLiters;
  }

  /**
   * Records what was left in the tank as one lap ended, and refreshes that driver's summaries.
   *
   * The refresh matters: lap history and focus frames arrive on different channels, so a lap's time
   * and its fuel almost never land together. Without re-summarising here, a lap's consumption would
   * stay null until the next history snapshot happened along.
   */
  private recordLapFuel(driverKey: string, lapNumber: number, fuelLeftLiters: number): void {
    let byLap = this.fuelByLap.get(driverKey);
    if (byLap === undefined) {
      byLap = new Map();
      this.fuelByLap.set(driverKey, byLap);
    }

    byLap.set(lapNumber, fuelLeftLiters);

    const history = this.getLapHistories()[driverKey];
    if (history !== undefined) {
      this.summarise(history);
      this.emitSoon();
    }
  }

  private applySlowFrame(message: SlowFrame, at: number): void {
    this.slowFrames = { ...this.slowFrames, [message.driverKey]: { message } };

    this.carFor(message.driverKey).push(message);
    this.noteHappenings(message);
    this.noteClock(message.clock ?? null, at);
    this.emitSoon();
  }

  /** Writes down what has gone up since the frame before. The first frame only says how it already was. */
  private noteHappenings({ driverKey, sample }: SlowFrame): void {
    const last = this.lastValues.get(driverKey) ?? new Map<string, number>();
    this.lastValues.set(driverKey, last);

    const raised: Happening[] = [];
    for (const [channel, kind, what] of HAPPENS) {
      const value = sample[channel];
      if (value === undefined) {
        continue;
      }

      const before = last.get(channel);
      last.set(channel, value);
      if (before !== undefined && value > before) {
        raised.push({
          at: this.getRace()?.at ?? 0,
          lap: sample.lapNumber ?? null,
          driverKey,
          kind,
          what,
        });
      }
    }

    if (raised.length > 0) {
      const all = [...(this.happenings[driverKey] ?? []), ...raised];
      this.happenings = { ...this.happenings, [driverKey]: all.slice(-MOST_HAPPENINGS) };
    }
  }
}
