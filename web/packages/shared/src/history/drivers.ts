import { least } from '../race/least';
import type { StoredRecording, StoredSession } from './contracts';

/** Somebody who sent data in a session. */
export interface StoredDriver {
  /** Their car in the timing. */
  readonly entryNumber: number;
  readonly name: string;
  readonly carName: string | undefined;
  /** See {@link StoredRecording.driverMismatch}. */
  readonly driverMismatch: boolean;
  /** In the order they began. More than one when the driver left and came back. */
  readonly recordings: readonly StoredRecording[];
  readonly lapCount: number;
  /** The fastest valid lap. */
  readonly bestLapMs: number | null;
  readonly sampleCount: number;
}

const sum = (values: readonly number[]) => values.reduce((total, value) => total + value, 0);

/** Everybody who sent data, in the order they began. */
export const driversOf = ({ recordings }: StoredSession): readonly StoredDriver[] =>
  [...Map.groupBy(recordings, ({ entryNumber }) => entryNumber)].map(([entryNumber, own]) => {
    const { playerName, driverName, carName } = own[0]!;

    return {
      entryNumber,
      // The name used in that session, and not one the driver has changed to since.
      name: playerName ?? driverName ?? 'Unknown driver',
      carName,
      driverMismatch: own.some(({ driverMismatch }) => driverMismatch),
      recordings: own,
      lapCount: sum(own.map(({ lapCount }) => lapCount)),
      bestLapMs: least(...own.map(({ bestLapMs }) => bestLapMs)),
      sampleCount: sum(own.map(({ sampleCount }) => sampleCount)),
    };
  });

/**
 * Tells those with the same name apart. Somebody who left and had to begin again from the first lap is
 * in the session twice.
 */
export function withOwnNames<
  Car extends { readonly entryNumber: number; readonly displayName: string },
>(cars: readonly Car[]): readonly Car[] {
  const seen = new Map<string, number>();

  return cars
    .toSorted((a, b) => a.entryNumber - b.entryNumber)
    .map((car) => {
      const times = (seen.get(car.displayName) ?? 0) + 1;
      seen.set(car.displayName, times);
      return times === 1 ? car : { ...car, displayName: `${car.displayName} (${times})` };
    });
}
