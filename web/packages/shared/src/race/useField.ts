import { useMemo } from 'react';
import type { TowerRow } from '../live/contracts';
import { carClasses, shortNames } from './names';

/** Names and classes. Only who is in the session decides these, and not how they are doing. */
export function useField(rows: readonly TowerRow[]) {
  const field = rows
    .map((row) => `${row.driverKey}\t${row.displayName}\t${row.simCarClassId ?? ''}`)
    .sort()
    .join('\n');

  return useMemo(() => {
    const cars = field.split('\n').map((line) => {
      const [driverKey = '', displayName = '', classId = ''] = line.split('\t');
      return { driverKey, displayName, simCarClassId: classId === '' ? null : classId };
    });

    return { names: shortNames(cars), classes: carClasses(cars) };
  }, [field]);
}
