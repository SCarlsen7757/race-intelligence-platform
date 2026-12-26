import type { TowerRow } from '../live/contracts';
import type { SimBase } from '../sim/sim';

type GroupOf = SimBase['carClassGroup'];

/** What cars have in common that race each other: their class, or the group that it is in. Null when it is not known. */
export const classKey = (groupOf: GroupOf, id: string | null | undefined): string | null =>
  id == null ? null : (groupOf(id)?.id ?? id);

const byNumber = (a: string, b: string) => a.localeCompare(b, 'en', { numeric: true });

/**
 * The number of each class of the field, in an order that never changes. Those in one group have the same. Empty when
 * all cars are in the same class.
 */
export function carClasses(
  rows: readonly Pick<TowerRow, 'simCarClassId'>[],
  groupOf: GroupOf,
): ReadonlyMap<string, number> {
  const ids = [...new Set(rows.map((row) => row.simCarClassId).filter((id) => id != null))].sort(
    byNumber,
  );
  const keys = [...new Set(ids.map((id) => classKey(groupOf, id)!))].sort(byNumber);

  return new Map(ids.length < 2 ? [] : ids.map((id) => [id, keys.indexOf(classKey(groupOf, id)!)]));
}

/** What a class is called, after the group that it is in. Undefined when neither has a name. */
export function classLabel(
  { carClassName, carClassGroup }: Pick<SimBase, 'carClassName' | 'carClassGroup'>,
  id: string | null | undefined,
): string | undefined {
  const names = id == null ? [] : [carClassGroup(id)?.name, carClassName(id)];

  return [...new Set(names.filter((name) => name !== undefined))].join(', ') || undefined;
}

/**
 * The place of each car in its class. The simulator knows it, but not that several classes count as one, so there it is
 * counted here. Then there is none behind a car that is missing or has no class, because it could be in the same one.
 */
export function placesInClass(
  rows: readonly TowerRow[],
  groupOf: GroupOf,
): ReadonlyMap<string, number> {
  const mergedOf = ({ simCarClassId: id }: TowerRow) => {
    const group = id == null ? undefined : groupOf(id);
    return group !== undefined && group.size > 1 ? group : undefined;
  };
  const places = new Map<string, number>();
  const counts = new Map<string, number>();
  const ordered = rows
    .filter((row) => row.position != null)
    .sort((a, b) => a.position! - b.position!);
  let complete = true;
  ordered.forEach((row, i) => {
    complete &&= row.position! <= i + 1 && row.simCarClassId != null;
    const group = mergedOf(row);
    if (complete && group !== undefined) {
      const place = (counts.get(group.id) ?? 0) + 1;
      counts.set(group.id, place);
      places.set(row.driverKey, place);
    }
  });
  rows.forEach((row) => {
    if (row.positionInClass != null && mergedOf(row) === undefined) {
      places.set(row.driverKey, row.positionInClass);
    }
  });

  return places;
}
