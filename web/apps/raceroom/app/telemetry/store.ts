import type {
  CarFrameMessage,
  LapHistoryMessage,
} from '@race-intelligence/shared/live/contracts.ts';
import { LiveStore } from '@race-intelligence/shared/live/store.ts';
import type { RaceRoomSample } from './channels.gen';
import type { FocusFrame, SlowFrame, StintFrame } from './contracts';
import { CarHistory } from '../car/CarHistory';
import { LapRecorder } from '../laps/LapRecorder';
import { LapTrace } from './lapTrace';
import { orNaN } from './slowChannels';
import {
  newTraces,
  pushGap,
  SLOW_SCALAR_CHANNELS,
  SLOW_WHEEL_CHANNELS,
  type FocusTraces,
} from './traces';

/**
 * One assist flag as a ring holds it: 1 intervening, 0 watched and quiet, NaN never reported.
 *
 * Nullish rather than falsy, which is the whole point. `flag ? 1 : NaN` reads the same for a
 * simulator that said "no" and one that said nothing, and those are the two cases a trace has to
 * keep apart — see {@link FocusTraces.absActive}.
 */
function assistState(flag: boolean | null | undefined): number {
  return flag === null || flag === undefined ? Number.NaN : flag ? 1 : 0;
}

/** One completed lap's derived numbers, as the fuel and pace widgets read them. */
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

/**
 * How many events one driver's timeline keeps.
 *
 * A race generates a few dozen: a handful of flag periods, the push-to-pass activations, the
 * incidents. Two hundred is far more than any session produces and small enough that the array can
 * live in React state, which is what a list that changes a few times an hour wants.
 */
export const EVENT_LOG_CAPACITY = 200;

/** What happened, as the timeline reads it. */
export interface RaceEvent {
  /** Distinct per event, so React has a key that does not shift when the log is trimmed. */
  id: number;
  /** When it was noticed, from the slow frame that carried it. */
  atUtc: string;
  /** The same on the clock of the timing, and the lap the car was on. */
  at: number;
  lap: number | null;
  kind: 'flag' | 'drs' | 'pushToPass' | 'incident';
  label: string;
}

/**
 * The flag channels the timeline watches, and what to call each when it starts.
 *
 * Flags are counts rather than booleans in RaceRoom, so "raised" means the count went up — a second
 * yellow while the first is still out is a second event and should read as one.
 */
const FLAG_EVENTS = [
  ['flagYellow', 'Yellow flag'],
  ['flagBlue', 'Blue flag'],
  ['flagBlack', 'Black flag'],
  ['flagWhite', 'White flag'],
  ['flagCheckered', 'Chequered flag'],
  ['flagBlackAndWhite', 'Black and white flag'],
  ['flagGreen', 'Green flag'],
] as const satisfies readonly (readonly [keyof RaceRoomSample, string])[];

/** The flags that say something for as long as they are out. Green only marks that another one ended. */
export const STANDING_FLAGS = FLAG_EVENTS.filter(([key]) => key !== 'flagGreen');

/** One slow frame, as a panel reads it. */
export interface SlowSnapshot {
  /** The message as it arrived, still carrying its capture time. */
  message: SlowFrame;
}

/** Everything held for one followed driver. Plain fields — none of this goes through React. */
interface DriverFocus {
  frame: FocusFrame | null;
  traces: FocusTraces;
  framesReceived: number;
  /** The last tyre readings, for widgets reading the tread spread and the operating window. */
  stint: StintFrame | null;
  /**
   * The capture time of the slow frame last pushed into the rings.
   *
   * The slow channel is already decimated by the collector, so the rings follow the frames rather
   * than a clock. This is what stops a re-delivered or repeated frame being counted twice — the
   * sample index has to advance once per frame, or a stint's width would depend on how the socket
   * happened to behave.
   */
  lastSlowCapturedAtUtc: string | null;

  /** The lap being recorded, or null before the first frame names one. */
  currentLap: LapTrace | null;
  /**
   * Fuel on the last frame seen, so a lap can be closed with the reading it ended on.
   *
   * The frame that reports the new lap number is already into the next lap, so its fuel belongs to
   * that lap and not the one just finished. This holds the previous one.
   */
  lastFuelLeftLiters: number;
  /**
   * `simulationTime` when the current lap started, so elapsed time is a subtraction.
   *
   * Taken from the frame rather than the wall clock: the simulator's own clock is the only one that
   * stops when the game is paused and does not drift against the samples it stamps.
   */
  currentLapStartedAt: number;
  /**
   * Complete laps observed this session, keyed by lap number.
   *
   * This map deliberately grows with the number of laps completed while the driver is followed.
   * Every 1,000-bin trace remains available for historical comparison until {@link resetFocus}; a
   * later lap must never evict an earlier reference lap during the same room.
   */
  readonly completedLaps: Map<number, LapTrace>;
}

/**
 * RaceRoom's telemetry for the followed cars, on top of what every dashboard shows.
 *
 * **Three rates, and a widget may read across them.** Every frame carries `capturedAtUtc` off the
 * same clock, so how stale one side of a mix is can always be computed. The brake tile is the case
 * worth naming: pressure is fast and temperature is slow, so for a second after a pit exit the two
 * describe different moments. Holding the pressure back to match would throw away a 60 Hz trace to
 * make a 1 Hz number look punctual. Only where a mixed reading would mislead should a widget say so.
 */
export class RaceRoomStore extends LiveStore {
  /**
   * Everything held per followed driver, keyed by driver key.
   *
   * A map rather than a single slot because two drivers can be compared side by side, and the two
   * streams must never mix: one set of rings per car is what makes "the same row means the same
   * channel in both" true of the data and not only of the layout.
   */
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

  /**
   * What has happened to each driver, in the order it happened.
   *
   * React state rather than a ring, for the reason the lap summaries are: a race produces a few
   * dozen of these and they arrive minutes apart. A flag or an activation is also the one kind of
   * telemetry that is worthless as an instant — a light that blinks and goes out tells you nothing
   * about the lap you were watching when it happened.
   */
  private events: Readonly<Record<string, readonly RaceEvent[]>> = {};

  /** The counts a transition is measured against, so a standing flag is not raised every second. */
  private readonly lastEventState = new Map<string, Map<string, number>>();

  private nextEventId = 1;

  getSlowFrames = (): Readonly<Record<string, SlowSnapshot>> => this.slowFrames;
  getLapSummaries = (): Readonly<Record<string, readonly LapSummary[]>> => this.lapSummaries;
  getEvents = (): Readonly<Record<string, readonly RaceEvent[]>> => this.events;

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

  /**
   * One driver's latest tyre readings, or null before the first stint frame has arrived.
   *
   * Unlike {@link frameFor} this is safe to read from a render: it changes at about 1 Hz and the
   * store emits when it does, so the widgets that want the tread spread or the operating window read
   * it as ordinary React state rather than from a paint loop.
   */
  stintFor(driverKey: string): StintFrame | null {
    return this.focus.get(driverKey)?.stint ?? null;
  }

  /**
   * One driver's rolling traces, created on demand.
   *
   * Created rather than returned-or-null because the panels mount before the first frame arrives and
   * hold the reference for their lifetime: handing out a placeholder that was later replaced would
   * leave every paint loop reading rings nothing writes to.
   */
  tracesFor(driverKey: string): FocusTraces {
    return this.ensureFocus(driverKey).traces;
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

  /** Frames received for one driver — a dropped-frame readout for the debug corner. */
  framesReceivedFor(driverKey: string): number {
    return this.focus.get(driverKey)?.framesReceived ?? 0;
  }

  /**
   * Writes the outage into every ring instead of clearing them.
   *
   * A two-second hiccup rejoins the same room, so a pedal trace should not restart from empty with
   * nothing on screen to explain the blank. {@link resetFocus} is the answer for a room switch.
   */
  override interruptFocus(): void {
    for (const entry of this.focus.values()) {
      pushGap(entry.traces);

      // Dropped rather than held. `LiveReadout` paints the last frame forever, so keeping it would
      // leave the speed sitting at 217 km/h through an outage — a held value presented as current.
      // Null falls back to the placeholder, which is the honest rendering.
      entry.frame = null;

      // Measured against the wrong side of the gap otherwise: an interval that elapsed during the
      // outage would swallow the first frame back instead of sampling it.
      entry.stint = null;

      // Cleared for the same reason, from the other direction: the hub re-sends slow frames on re-focus,
      // and a repeated capture time would otherwise be mistaken for the duplicate this guards
      // against and dropped — leaving the first document back out of the rings entirely.
      entry.lastSlowCapturedAtUtc = null;
    }

    this.cars.forEach((car) => car.interrupt());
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
    this.lastEventState.clear();
    const hadEvents = Object.keys(this.events).length > 0;
    this.events = {};

    super.resetFocus();

    if (hadEvents) {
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

  /** The lap being driven, for a delta chart to compare against the reference. */
  currentLapFor(driverKey: string): LapTrace | null {
    return this.focus.get(driverKey)?.currentLap ?? null;
  }

  /**
   * The lap a delta is measured against: this session's fastest clean, completely observed lap.
   *
   * Three rules, and the middle one is the one worth stating plainly. A lap is eligible when:
   *
   * - it was observed from the line to the line, so there are no holes to compare against;
   * - the simulator did not explicitly refuse it. **`valid === undefined` is unknown, not
   *   invalid** — `contracts.ts` says as much about personal bests, and the same holds here.
   *   Disqualifying every lap a simulator declined to comment on would leave most sessions with no
   *   reference at all, which is worse than measuring against a lap that might have had a wheel
   *   over a kerb;
   * - it has a recorded time to be fastest by.
   *
   * Pit laps and out laps need no special case. They are slow, so they never win.
   */
  referenceLapFor(driverKey: string): LapTrace | null {
    const entry = this.focus.get(driverKey);
    if (entry === undefined) {
      return null;
    }

    const laps = this.getLapHistories()[driverKey]?.laps ?? [];

    let best: LapTrace | null = null;
    let bestMs = Number.POSITIVE_INFINITY;

    for (const record of laps) {
      if (record.valid === false || record.lapTimeMs === null || record.lapTimeMs === undefined) {
        continue;
      }

      const trace = entry.completedLaps.get(record.lapNumber);
      if (trace === undefined || record.lapTimeMs >= bestMs) {
        continue;
      }

      best = trace;
      bestMs = record.lapTimeMs;
    }

    return best;
  }

  protected override keepOnly(driverKeys: ReadonlySet<string>): boolean {
    for (const driverKey of [...this.focus.keys()]) {
      if (!driverKeys.has(driverKey)) {
        this.focus.delete(driverKey);
        this.recorders.get(driverKey)?.stop();
        this.cars.get(driverKey)?.interrupt();
      }
    }

    const kept = Object.entries(this.slowFrames).filter(([driverKey]) => driverKeys.has(driverKey));
    const droppedSlow = kept.length !== Object.keys(this.slowFrames).length;
    if (droppedSlow) {
      this.slowFrames = Object.fromEntries(kept);
    }

    return super.keepOnly(driverKeys) || droppedSlow;
  }

  /** A slow frame is a snapshot with an age: held through an outage, it would claim to be current. */
  protected override forgetVisible(): boolean {
    const hadSlow = Object.keys(this.slowFrames).length > 0;
    if (hadSlow) {
      this.slowFrames = {};
    }

    return super.forgetVisible() || hadSlow;
  }

  /** Reads a car frame's payload as the shape the RaceRoom collector sends at that rate. */
  protected override applyCar({ driverKey, capturedAtUtc, rate, payload }: CarFrameMessage): void {
    const frame = { ...(payload as object), driverKey, capturedAtUtc };

    switch (rate) {
      case 'Fast':
        this.applyFocus(frame as FocusFrame);
        break;

      case 'Medium':
        this.applyStint(frame as StintFrame);
        break;

      case 'Slow':
        this.applySlowFrame(frame as SlowFrame);
        break;
    }
  }

  /**
   * Turns one driver's lap history into the per-lap numbers the fuel and pace widgets read.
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
        traces: newTraces(),
        framesReceived: 0,
        stint: null,
        lastSlowCapturedAtUtc: null,
        currentLap: null,
        currentLapStartedAt: 0,
        lastFuelLeftLiters: Number.NaN,
        completedLaps: new Map(),
      };

      this.focus.set(driverKey, entry);
    }

    return entry;
  }

  private applyFocus(frame: FocusFrame): void {
    const entry = this.ensureFocus(frame.driverKey);

    entry.frame = frame;
    entry.framesReceived++;

    // Pedals are absent on some simulators rather than zero, and a missing throttle must not be
    // plotted as a lifted one. NaN leaves a gap in the trace, which is the honest rendering.
    entry.traces.throttle.push(frame.throttle ?? Number.NaN);
    entry.traces.brake.push(frame.brake ?? Number.NaN);
    entry.traces.clutch.push(frame.clutch ?? Number.NaN);
    entry.traces.steering.push(frame.steering);
    entry.traces.speed.push(frame.speedMetersPerSecond);

    // Gear is nullable on the wire and neutral is a real gear, so an unreported gearbox has to be a
    // hole rather than a zero — the same discipline the pedals follow.
    entry.traces.gear.push(frame.gear ?? Number.NaN);
    entry.traces.engineRpm.push(frame.engineRpm);

    // Three-valued on purpose — see the remarks on `FocusTraces.absActive`. `?? null` first, so a
    // reported `false` becomes 0 and an absent one becomes NaN; `frame.absActive ? 1 : NaN` would
    // quietly turn "not intervening" into "not reported" and lose the baseline.
    entry.traces.absActive.push(assistState(frame.absActive));
    entry.traces.tractionControlActive.push(assistState(frame.tractionControlActive));

    // On the pedals' index, not the tyres'. A null stays NaN so an unreported corner draws as a
    // hole: at zero it would read as a brake that did nothing, which is a different and much more
    // alarming claim than "not measured".
    for (let wheel = 0; wheel < 4; wheel++) {
      entry.traces.brakePressureKiloNewtons[wheel]!.push(
        frame.brakePressureKiloNewtons[wheel] ?? Number.NaN,
      );
    }

    this.pushLapSample(entry, frame);
    this.lapsFor(frame.driverKey).push(frame);
    this.carFor(frame.driverKey).brake(frame);
  }

  /**
   * Adds one sample to the tyre rings, from the frame that carries them.
   *
   * **No decimation here.** The stint frame arrives at about 1 Hz because the publisher sends it at
   * that rate, so one arrival is one sample.
   *
   * The same NaN discipline the pedals follow, and for the same reason: tyre arrays are nullable on
   * the wire, and a wheel the simulator did not report must leave a hole rather than being bridged
   * into a confident line — or, worse, drawn at zero, which for a pressure reads as a flat tyre.
   */
  private applyStint(message: StintFrame): void {
    // `ensureFocus` rather than a lookup, because the two channels race. A stint frame is sent on
    // joining and then about once a second, so on a slow first poll it can easily arrive before the
    // first focus frame — and requiring focus to have landed first would silently discard the
    // opening tyre reading of every session, leaving the stint rings a second short at the one
    // moment a race engineer is watching them fill.
    const entry = this.ensureFocus(message.driverKey);

    entry.stint = message;

    for (let wheel = 0; wheel < 4; wheel++) {
      entry.traces.tyres.pressureKpa[wheel]!.push(message.tyrePressureKpa[wheel] ?? Number.NaN);
      entry.traces.tyres.wear[wheel]!.push(message.tyreWear[wheel] ?? Number.NaN);
      // The middle of the tread is what the stint trace plots — one line per tyre, which is the
      // question "is this corner running away from its opposite number". The shoulders and the
      // window ride the same message and are read straight off it by the widgets that want them: a
      // spread is drawn at one instant across the car, and a band does not move, so neither is
      // something a ring of samples over fifteen minutes would answer better.
      entry.traces.tyres.temperatureCelsius[wheel]!.push(
        message.tyreTemperatureCelsius[wheel]?.middle ?? Number.NaN,
      );
    }

    // Through React, like slow frames and for the same reason: at roughly 1 Hz the render cost is
    // irrelevant, and the widgets reading the tread spread and the operating window want a value
    // rather than a ring.
    this.emit();
  }

  /**
   * Records where the car is on its lap, closing the previous lap when the counter moves.
   *
   * The lap counter and the wrap of `trackPositionFraction` arrive in the same frame only by luck,
   * which is what `LapTrace.push` refuses a backwards fraction for. Here the counter is trusted
   * over the fraction: a lap ends when the simulator says it did.
   */
  private pushLapSample(entry: DriverFocus, frame: FocusFrame): void {
    const fraction = frame.trackPositionFraction;

    if (entry.currentLap === null || entry.currentLap.lapNumber !== frame.lapNumber) {
      // Kept only if it was watched end to end. A partial lap is useless as a reference and
      // misleading as a comparison, and this is the one place that can tell.
      if (entry.currentLap !== null && entry.currentLap.isComplete()) {
        entry.completedLaps.set(entry.currentLap.lapNumber, entry.currentLap);
      }

      if (entry.currentLap !== null && entry.stint !== null) {
        const byLap =
          this.tyreWearByLap.get(frame.driverKey) ?? new Map<number, readonly (number | null)[]>();
        this.tyreWearByLap.set(
          frame.driverKey,
          byLap.set(entry.currentLap.lapNumber, entry.stint.tyreWear),
        );
      }

      if (entry.currentLap !== null && Number.isFinite(entry.lastFuelLeftLiters)) {
        this.recordLapFuel(frame.driverKey, entry.currentLap.lapNumber, entry.lastFuelLeftLiters);
      }

      entry.currentLap = new LapTrace(frame.lapNumber);
      entry.currentLapStartedAt = frame.simulationTime;
    }

    entry.lastFuelLeftLiters = frame.fuelLeftLiters;

    if (fraction === null || fraction === undefined) {
      return;
    }

    entry.currentLap.push(fraction, frame.simulationTime - entry.currentLapStartedAt);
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
      this.emit();
    }
  }

  /**
   * Records one slow frame: kept for React, and pushed into the slow rings.
   */
  private applySlowFrame(message: SlowFrame): void {
    this.slowFrames = { ...this.slowFrames, [message.driverKey]: { message } };

    this.pushSlowSample(this.ensureFocus(message.driverKey), message);
    this.carFor(message.driverKey).push(message);
    this.recordEvents(message);
    this.noteClock(message.clock ?? null);
    this.emit();
  }

  /**
   * Notices what has started since the last frame, and writes it to the timeline.
   *
   * **Transitions, never states.** Slow frames arrive about once a second, so recording "a yellow is
   * out" would write sixty entries a minute for one flag period and bury the two events that
   * mattered. Every channel here is therefore a counter compared against its previous value, and
   * only an increase is an event — which also means a second yellow raised while the first still
   * stands reads as a second event, because the count went up again.
   *
   * The counters are held per driver and seeded on the first frame rather than from zero. A viewer
   * joining a session under a yellow should not be told the flag has just come out; the first frame
   * says what is already true, and only what changes afterwards is news.
   */
  private recordEvents(message: SlowFrame): void {
    const sample = message.sample;

    let previous = this.lastEventState.get(message.driverKey);
    const seeding = previous === undefined;
    if (previous === undefined) {
      previous = new Map();
      this.lastEventState.set(message.driverKey, previous);
    }

    const raised: RaceEvent[] = [];

    const note = (
      key: string,
      value: number | undefined,
      kind: RaceEvent['kind'],
      label: string,
    ) => {
      if (value === undefined) {
        return;
      }

      const before = previous.get(key);
      previous.set(key, value);

      // Seeding is the join-mid-session case: the first frame establishes the baseline and
      // announces nothing, however much of the race it has already missed.
      if (seeding || before === undefined || value <= before) {
        return;
      }

      raised.push({
        id: this.nextEventId++,
        atUtc: message.capturedAtUtc,
        at: this.getRace()?.at ?? 0,
        lap: sample.lapNumber ?? null,
        kind,
        label,
      });
    };

    for (const [flag, label] of FLAG_EVENTS) {
      note(`flag:${flag}`, sample[flag], 'flag', label);
    }

    // DRS and push-to-pass report engagement as 0 or 1 rather than as a tally, and the same
    // increase test reads them correctly: 0 → 1 is an activation, and a later 0 → 1 is the next
    // one. `amountLeft` would have been the obvious counter and is the wrong one — it counts
    // activations *remaining*, so it falls as they are spent and would never register at all.
    note('drs', sample.drsEngaged, 'drs', 'DRS engaged');
    note('p2p', sample.pushToPassEngaged, 'pushToPass', 'Push to pass');
    note('incidents', sample.incidentPoints, 'incident', 'Incident points');

    if (raised.length === 0) {
      return;
    }

    const existing = this.events[message.driverKey] ?? [];
    this.events = {
      ...this.events,
      [message.driverKey]: [...existing, ...raised].slice(-EVENT_LOG_CAPACITY),
    };
  }

  /**
   * Adds one sample to the slow rings, once per frame.
   *
   * An unreported channel still advances the rings, writing NaN. Skipping it instead would close the
   * gap in the trace and draw a line through the outage, which is the same lie `spanGaps: false` is
   * set everywhere to prevent — the reading genuinely was not taken, and the chart should say so.
   */
  private pushSlowSample(entry: DriverFocus, message: SlowFrame): void {
    if (entry.lastSlowCapturedAtUtc === message.capturedAtUtc) {
      return;
    }

    entry.lastSlowCapturedAtUtc = message.capturedAtUtc;
    const sample = message.sample;

    for (const [ring, fields] of SLOW_WHEEL_CHANNELS) {
      for (let wheel = 0; wheel < 4; wheel++) {
        entry.traces.slow[ring][wheel]!.push(orNaN(sample[fields[wheel]!]));
      }
    }

    for (const ring of SLOW_SCALAR_CHANNELS) {
      entry.traces.slow[ring].push(orNaN(sample[ring]));
    }
  }
}
