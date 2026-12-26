import { useMemo } from 'react';
import type { TowerRow } from '../live/contracts';
import { useSimBase } from '../sim/sim';
import { carClasses } from './classes';
import { shortNames } from './names';

/** What is decided by who is in the session, and not by how they are doing. */
export interface Field {
  /** How each car is labelled where a whole name has no room. */
  readonly names: ReadonlyMap<string, string>;
  /** The number of each class. Those that count as one have the same. Empty when all are in the same one. */
  readonly classes: ReadonlyMap<string, number>;
}

/** Only worked out again when somebody comes or leaves. */
export function useField(rows: readonly TowerRow[]): Field {
  const { carClassGroup } = useSimBase();
  const field = rows
    .map((row) => `${row.driverKey}\t${row.displayName}\t${row.simCarClassId ?? ''}`)
    .sort()
    .join('\n');

  return useMemo(() => {
    const cars = field.split('\n').map((line) => {
      const [driverKey = '', displayName = '', classId = ''] = line.split('\t');
      return { driverKey, displayName, simCarClassId: classId === '' ? null : classId };
    });

    return { names: shortNames(cars), classes: carClasses(cars, carClassGroup) };
  }, [field, carClassGroup]);
}
