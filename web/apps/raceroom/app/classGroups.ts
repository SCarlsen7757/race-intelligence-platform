import type { CarClassGroup } from '@race-intelligence/shared/sim/sim.ts';
import type { ClassGroup } from '../settings';

/** The group that each class is in. */
export function classGroups(
  groups: readonly ClassGroup[],
): (id: string) => CarClassGroup | undefined {
  const byId = new Map(
    groups.flatMap(({ name, ids }) =>
      ids.map((id) => [id, { id: ids[0]!, name, size: ids.length }] as const),
    ),
  );

  return (id) => byId.get(id);
}
