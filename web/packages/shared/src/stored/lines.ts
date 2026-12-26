import { gapInWords } from '../race/gaps';
import { ticks } from '../compare/scale';
import type { LapRecord } from '../live/contracts';
import type { LapLines } from '../race/drawLapLines';
import type { BookedLap } from '../race/RaceBook';
import { raceGaps, type CarReport } from './raceReport';

/** So many cars have to be on the chart with everything they did. The rest are cut off where they leave it. */
const NEAREST = 4;
const LEAST_SECONDS = 5;

/** The gaps from the driver to everybody else at the end of every lap. Null when there are none. */
export function gapLines(
  driver: CarReport,
  cars: readonly CarReport[],
  names: ReadonlyMap<string, string>,
): LapLines | null {
  const others = cars
    .filter((car) => car !== driver)
    .map((car) => ({ car, points: raceGaps(driver, car) }))
    .filter(({ points }) => points.length > 0);
  if (others.length === 0) {
    return null;
  }

  // Of those that were there to the end. One who retired beside the driver is no rival.
  const usual = ({ points }: (typeof others)[number]) =>
    points.reduce((sum, { value }) => sum + Math.abs(value), 0) / points.length;
  const long = others.filter(({ points }) => points.at(-1)!.lap === driver.lapsDone);
  const nearest = (long.length > 0 ? long : others)
    .sort((a, b) => usual(a) - usual(b))
    .slice(0, NEAREST);
  const room = Math.max(
    LEAST_SECONDS,
    ...nearest.flatMap(({ points }) => points.map(({ value }) => Math.abs(value))),
  );
  const laps = driver.laps.map(({ lapNumber }) => lapNumber);

  return {
    lines: [
      ...others.map(({ car, points }) => ({
        name: names.get(car.key) ?? '',
        chosen: false,
        near: nearest.some((other) => other.car === car),
        points,
        stops: [],
        // Its name would be at the edge, where it is not.
        out: Math.abs(points.at(-1)!.value) > room || !car.finished,
      })),
      {
        name: names.get(driver.key) ?? '',
        chosen: true,
        points: laps.map((lap) => ({ lap, value: 0 })),
        stops: [],
        out: false,
      },
    ],
    laps: [laps[0]!, laps.at(-1)!],
    range: [-room, room],
    levels: ticks(-room, room, room / 3),
    label: (value) => `${Math.abs(value)}${value === 0 ? '' : ' s'}`,
    words: gapInWords,
    crowd: true,
  };
}

/** Everybody's place at the end of every lap, from the grid on. */
export const booked = (
  cars: readonly CarReport[],
): ReadonlyMap<string, readonly Omit<BookedLap, 'at'>[]> =>
  new Map(
    cars.map(({ key, gridPosition, laps, pitVisits }) => [
      key,
      [
        ...(gridPosition === undefined ? [] : [{ lap: 0, position: gridPosition, pit: false }]),
        ...laps.map(({ lapNumber: lap, position = null }) => ({
          lap,
          position,
          pit: pitVisits.some(({ inLap, outLap }) => lap >= inLap && lap <= outLap),
        })),
      ],
    ]),
  );

/** The laps in the form that the live charts get them in. */
export const histories = (
  cars: readonly CarReport[],
): Readonly<Record<string, { readonly laps: readonly LapRecord[] }>> =>
  Object.fromEntries(
    cars.map(({ key, laps }) => [
      key,
      {
        laps: laps.map(({ lapNumber, lapTimeMs = null, sectorMs, isValid = null }) => ({
          lapNumber,
          lapTimeMs,
          sectorMs: [...sectorMs],
          valid: isValid,
        })),
      },
    ]),
  );
