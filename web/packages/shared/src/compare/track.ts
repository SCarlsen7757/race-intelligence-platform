import { lapGrid } from '../lap/lapCurve';

/** Fine enough that no brake point moves by more than a metre. */
const METRES_PER_STEP = 2;

/** The places at which laps are compared. */
export interface Track {
  /** Lap fractions, both ends included. */
  readonly grid: Float64Array;
  /** The last position in the grid. */
  readonly end: number;
  readonly metresPerStep: number;
  /** Null when the simulator did not report one. Places are then shown in percent of the lap. */
  readonly lengthMeters: number | null;
}

/** Only for the distance between places when the length is unknown. An ordinary circuit. */
const ASSUMED_LENGTH_METERS = 4000;

export function createTrack(lengthMeters: number | undefined): Track {
  const length = lengthMeters ?? ASSUMED_LENGTH_METERS;
  const end = Math.max(1, Math.round(length / METRES_PER_STEP));

  return {
    grid: lapGrid(end + 1),
    end,
    metresPerStep: length / end,
    lengthMeters: lengthMeters ?? null,
  };
}

/** A position in the grid as a number in {@link placeUnit}. */
export const placeValue = (track: Track, position: number): number =>
  track.lengthMeters === null ? (position / track.end) * 100 : position * track.metresPerStep;

export const placeUnit = (track: Track): string => (track.lengthMeters === null ? '%' : 'm');

const rounded = (track: Track, position: number): string =>
  placeValue(track, position).toFixed(track.lengthMeters === null ? 1 : 0);

export const formatPlace = (track: Track, position: number): string =>
  `${rounded(track, position)} ${placeUnit(track)}`;

export const formatStretch = (track: Track, [from, to]: readonly [number, number]): string =>
  `${rounded(track, from)} to ${formatPlace(track, to)}`;
