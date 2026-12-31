/**
 * TypeScript mirrors of `RaceIntelligence.Live.Contracts.View`.
 *
 * Hand-written rather than generated. A handful of types is well under the threshold where a code
 * generator pays for its toolchain, and the drift these would otherwise be prone to is covered from
 * the C# side instead: `LiveViewContractShapeTests` asserts the serialized property names against
 * the names below, so a rename in C# fails the build rather than silently making a field
 * `undefined` here.
 *
 * Two conventions carried over from the wire, both worth knowing before reading a component:
 *
 * - **Durations are milliseconds**, never `TimeSpan` strings. Anything named `...Ms` is a number.
 * - **Nulls are omitted.** The hub serializes with `WhenWritingNull`, so an absent lap time is a
 *   missing property, not `null`. Every optional field is therefore `?: T | null` — either form
 *   can arrive depending on the field, and code must treat both as "not reported". It must not
 *   treat either as zero: a gap the simulator does not report is not a gap of 0.0s, and that
 *   distinction is what someone makes a pit call on.
 *
 * The rows of the timing are sent as a table. `readMessage` makes `TowerRow`s of it, so nothing else sees that.
 */

/** Where a merged value came from, and therefore how much of it there is. */
export type LiveDataTier = 'Observed' | 'Self';

/** One collector feeding a room. */
export interface LivePublisherSummary {
  clientId: string;
  clientName: string;
  driverName?: string | null;
  simDriverId?: string | null;
  connectedAtUtc: string;
}

/** One live session in the room list. */
export interface LiveRoomSummary {
  roomId: string;
  gameKey: string;
  trackName: string;
  layoutName: string;
  simLayoutId?: string | null;
  sessionType: number;
  driverCount: number;
  /** A stored session that is being played again, and not one that somebody is driving. */
  isReplay: boolean;
  /**
   * What the collectors call their recordings of it, also those that have left. Each of them finds the stored
   * session, if it was stored. Empty for a replay.
   */
  recordingIds: string[];
  publishers: LivePublisherSummary[];
  lastUpdatedAtUtc: string;
}

/** One row of the merged timing tower. */
export interface TowerRow {
  driverKey: string;
  displayName: string;
  /** Whether the game drives the car. */
  isComputer: boolean;
  carNumber?: number | null;
  simCarClassId?: string | null;
  simLiveryId?: string | null;
  position?: number | null;
  positionInClass?: number | null;
  completedLaps?: number | null;
  trackPositionFraction?: number | null;
  previousLapMs?: number | null;
  bestLapMs?: number | null;
  /**
   * Whether the most recently **completed** lap was valid — the one timed by `previousLapMs`.
   *
   * Absent until the hub has watched this driver finish a lap, which includes the first lap after
   * connecting mid-session. Absent is "not known" and must never render as invalid.
   */
  previousLapValid?: boolean | null;
  /** Cumulative splits. Entries are null for sectors not yet reached. */
  currentSectorMs: (number | null)[];
  previousSectorMs: (number | null)[];
  bestSectorMs: (number | null)[];
  gapToCarAheadMs?: number | null;
  inPitLane?: boolean | null;
  /** `PitStopStatus`: -1 unavailable, 0 two tyres unserved, 1 four unserved, 2 served. */
  pitStopStatus: number;
  pitStopCount?: number | null;
  /** `DriverFinishStatus`: -1 unavailable, 0 running, 1 finished, 2 DNF, 3 DNQ, 4 DNS, 5 DSQ. */
  finishStatus: number;
  penaltyCount?: number | null;
  tier: LiveDataTier;
}

export interface RoomListMessage {
  type: 'roomList';
  rooms: LiveRoomSummary[];
}

export interface TowerSnapshotMessage {
  type: 'towerSnapshot';
  roomId: string;
  capturedAtUtc: string;
  /** Seconds the session has been going on, in the time of the game. What laps and gaps are timed by. */
  sessionSeconds: number;
  /** How long ago the timing came, when this was sent. The same is sent again to a page that opens the session. */
  ageSeconds: number;
  drivers: TowerRow[];
  /** In order from the start line. Absent when the simulator does not report them. */
  sectors?: TrackSectorState[] | null;
}

/** One sector of the track. */
export interface TrackSectorState {
  /** Where it begins, as a share of the lap's length. */
  start?: number | null;
  /** Absent when it is not known, which is not the same as a clear track. */
  yellow?: boolean | null;
}

/**
 * Whether a session's mandatory pit window is accepting stops.
 *
 * Strings rather than the integer codes the per-car pit fields use. This message is low-rate, so the
 * bytes cost nothing, and a name cannot silently drift out of step with the server the way a
 * hand-maintained table of numbers does.
 *
 * `'Closed'` covers both "not open yet" and "already gone by" — the simulator does not distinguish
 * them, so neither does this. `'Unknown'` is when every car with a collector has made its stop, after
 * which the simulator no longer says. Whether one car has is in `TowerRow.pitStopStatus`.
 */
export type PitWindowStatus = 'Unknown' | 'Closed' | 'Open';

/**
 * What a pit window's bounds are counted in.
 *
 * Never inferred from the session type. The same integer is lap 25 in a lap race and the 25-minute
 * mark in a timed one, and guessing wrong puts a mandatory stop most of an hour from where it is.
 */
export type PitWindowUnit = 'Unknown' | 'Laps' | 'Minutes';

/** The session's mandatory pit window. */
export interface PitWindowState {
  status: PitWindowStatus;
  /**
   * Where the window opens, in `unit`, or absent when the simulator does not report it.
   *
   * Never a sentinel: the connector turns RaceRoom's `-1` into null, so this cannot say lap −1.
   */
  start?: number | null;
  /** Where the window closes, in `unit`. See `start`. */
  end?: number | null;
  unit: PitWindowUnit;
}

/**
 * What is true of the session itself rather than of any car in it.
 *
 * Sent once on watching a room and again whenever it changes — which is roughly twice a race. A
 * viewer joining mid-session is told the current state immediately rather than waiting for a change
 * that, for a window which opened ten minutes ago, would never come.
 */
export interface SessionStateMessage {
  type: 'sessionState';
  roomId: string;
  /**
   * One lap of this layout, in meters, or absent when no publisher reported it.
   *
   * This is what makes a lap's average speed computable: lap length over lap time. It is sent once
   * per session rather than as a speed on every `LapRecord` because it is constant — a derived
   * number repeated on every lap of every driver would bloat the largest message on the wire to save
   * one division.
   */
  layoutLengthMeters?: number | null;
  /** Absent when the session has no mandatory window, or the simulator reports none. */
  pitWindow?: PitWindowState | null;
  /** Absent when no publisher reports a race length. See `RaceLengthState`. */
  raceLength?: RaceLengthState | null;
}

/**
 * What ends the race.
 *
 * `'Time'` rather than `'Minutes'` — unlike a pit window's bounds, a duration crosses the wire in
 * seconds, and naming the unit after a figure it is not expressed in is how a division ends up out
 * by sixty.
 */
export type RaceLengthUnit = 'Unknown' | 'Laps' | 'Time';

/**
 * How long the race is.
 *
 * **Both figures may be present, and only `unit` says which one governs.** A simulator will happily
 * report a lap count in a session that ends on the clock. Reading whichever is non-null would divide
 * fuel by the wrong number and promise a margin in a race the car cannot finish, which is precisely
 * the mistake `PitWindowUnit` exists to prevent one field further down.
 */
export interface RaceLengthState {
  /** Total laps, or absent when the race is not run to a lap count. */
  laps?: number | null;
  /** Total length in seconds, or absent when not run to a clock. */
  durationSeconds?: number | null;
  unit: RaceLengthUnit;
}

/** How often a car frame of this kind is sent. */
export type LiveRate = 'Fast' | 'Slow';

/**
 * One followed driver's telemetry, exactly as their simulator's collector wrote it.
 *
 * The hub never looks inside `payload`, so its shape is an agreement between one simulator's
 * collector and that simulator's app. Shared code passes it on and never reads it either.
 */
export interface CarFrameMessage {
  type: 'carFrame';
  roomId: string;
  driverKey: string;
  capturedAtUtc: string;
  /**
   * When it came, on the clock of the timing. The last slow frame is sent again to whoever starts to follow the driver,
   * and can be from long before they went to the garage.
   */
  sessionSeconds: number;
  rate: LiveRate;
  payload: unknown;
}

/** One completed lap, as the hub's accumulator recorded it. */
export interface LapRecord {
  lapNumber: number;
  lapTimeMs?: number | null;
  /** Cumulative splits, exactly as on a tower row — S3 is the whole lap. */
  sectorMs: (number | null)[];
  /**
   * Whether the simulator still considered the lap valid when it completed.
   *
   * The hub captures this a tick before the lap counter increments, because the flag it comes from
   * describes the lap *in progress*.
   *
   * Absent when the simulator never reported it, which is **not** the same as invalid. Only an
   * explicit `false` means the lap was refused; unknown validity must not strike a lap through or
   * bar it from setting a personal best.
   */
  valid?: boolean | null;
}

/**
 * Every lap one driver has completed in this session.
 *
 * **Always a full snapshot for one driver, never a delta.** A snapshot can sit in a conflating
 * slot and be dropped in favour of a newer one without ever developing a hole, which is why the
 * hub sends history this way rather than as incremental lap events.
 */
export interface LapHistoryMessage {
  type: 'lapHistory';
  roomId: string;
  driverKey: string;
  laps: LapRecord[];
  /** Set once the per-driver cap has dropped the oldest laps, so the view can say so. */
  truncated: boolean;
}

/** The room turned out to be the same session as another one. The drivers keep their keys. */
export interface RoomMovedMessage {
  type: 'roomMoved';
  roomId: string;
  movedTo: string;
}

export interface LiveErrorMessage {
  type: 'error';
  code: LiveErrorCode;
  message: string;
  /** Whose telemetry is missing. The error is over when some of it comes. */
  driverKey?: string;
  /** Which room is gone. Another one may have been asked for since. */
  roomId?: string;
}

export type LiveViewMessage =
  | RoomListMessage
  | SessionStateMessage
  | TowerSnapshotMessage
  | CarFrameMessage
  | LapHistoryMessage
  | RoomMovedMessage
  | LiveErrorMessage;

/** Mirrors `LiveErrorCodes`. Branch on these, never on the message text. */
export type LiveErrorCode =
  'roomClosed' | 'unknownDriver' | 'noTelemetryForDriver' | 'notWatchingRoom' | 'malformedCommand';

/** Subscribes to a room's timing tower, or leaves with `roomId: null`. */
export interface WatchRoomCommand {
  type: 'watchRoom';
  roomId: string | null;
}

/**
 * Adds a driver to the set whose full-rate channels this viewer receives.
 *
 * Additive and uncapped, following the same pattern `subscribeLapHistory` does — a race engineer
 * comparing several cars at once needs all of them on screen, not just two.
 */
export interface FocusDriverCommand {
  type: 'focusDriver';
  driverKey: string;
}

/** Drops one driver's full-rate stream, leaving every other focus untouched. */
export interface UnfocusDriverCommand {
  type: 'unfocusDriver';
  driverKey: string;
}

/**
 * Asks for one driver's lap history. Several can be subscribed at once, because a race engineer
 * comparing stints has more than one row open.
 */
export interface SubscribeLapHistoryCommand {
  type: 'subscribeLapHistory';
  driverKey: string;
}

/** Drops one driver's lap history, leaving every other subscription untouched. */
export interface UnsubscribeLapHistoryCommand {
  type: 'unsubscribeLapHistory';
  driverKey: string;
}

export type LiveViewCommand =
  | WatchRoomCommand
  | FocusDriverCommand
  | UnfocusDriverCommand
  | SubscribeLapHistoryCommand
  | UnsubscribeLapHistoryCommand;
