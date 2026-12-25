import { least } from '../race/least';
import type { StoredRecording, StoredSession } from './contracts';

/** Somebody who sent data in a session. */
export interface StoredDriver {
  /** Their car in the timing. */
  readonly entryNumber: number;
  /** See {@link StoredRecording.driverId}. */
  readonly driverId: string | undefined;
  /** The driver's newest name. */
  readonly name: string;
  /** Not the same as somebody else's in the session, see {@link withOwnNames}. */
  readonly displayName: string;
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
export function driversOf({ recordings }: StoredSession): readonly StoredDriver[] {
  const drivers = [...Map.groupBy(recordings, ({ entryNumber }) => entryNumber)];
  const nameOf = ({ driverName }: StoredRecording) => driverName ?? 'Unknown driver';
  const names = new Map(
    withOwnNames(
      drivers.map(([entryNumber, own]) => ({ entryNumber, displayName: nameOf(own[0]!) })),
    ).map(({ entryNumber, displayName }) => [entryNumber, displayName]),
  );

  return drivers.map(([entryNumber, own]) => {
    const { carName } = own[0]!;

    return {
      entryNumber,
      driverId: own.find(({ driverId }) => driverId !== undefined)?.driverId,
      name: nameOf(own[0]!),
      displayName: names.get(entryNumber)!,
      carName,
      driverMismatch: own.some(({ driverMismatch }) => driverMismatch),
      recordings: own,
      lapCount: sum(own.map(({ lapCount }) => lapCount)),
      bestLapMs: least(...own.map(({ bestLapMs }) => bestLapMs)),
      sampleCount: sum(own.map(({ sampleCount }) => sampleCount)),
    };
  });
}

/** Whether it is the same person in two sessions. Without an id of both there is only the name to go by. */
export const isSameDriver = (
  one: Pick<StoredDriver, 'driverId' | 'name'>,
  other: Pick<StoredDriver, 'driverId' | 'name'>,
) =>
  one.driverId === undefined || other.driverId === undefined
    ? one.name === other.name
    : one.driverId === other.driverId;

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
