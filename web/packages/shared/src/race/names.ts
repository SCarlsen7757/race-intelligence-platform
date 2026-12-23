import type { TowerRow } from '../live/contracts';

const letters = (name: string) => name.replace(/[^\p{L}\p{N}]/gu, '');

/** Three letters for each driver, of the last name. Two who would get the same also get an initial. */
export function shortNames(
  rows: readonly Pick<TowerRow, 'driverKey' | 'displayName'>[],
): ReadonlyMap<string, string> {
  const parts = rows.map(({ driverKey, displayName }) => {
    const words = displayName.split(/\s+/).map(letters).filter(Boolean);
    const last = words.at(-1) ?? '';
    return { driverKey, first: words.length > 1 ? words[0]! : '', last };
  });
  const plain = parts.map(({ last }) => last.slice(0, 3).toUpperCase());

  return new Map(
    parts.map(({ driverKey, first, last }, i) => [
      driverKey,
      first !== '' && plain.indexOf(plain[i]!) !== plain.lastIndexOf(plain[i]!)
        ? (first.slice(0, 1) + last.slice(0, 2)).toUpperCase()
        : plain[i]!,
    ]),
  );
}

/** Each class of the field in an order that never changes. Empty when all cars are in the same one. */
export function carClasses(
  rows: readonly Pick<TowerRow, 'simCarClassId'>[],
): ReadonlyMap<string, number> {
  const ids = [...new Set(rows.map((row) => row.simCarClassId).filter((id) => id != null))].sort(
    (a, b) => a.localeCompare(b, 'en', { numeric: true }),
  );

  return new Map(ids.length < 2 ? [] : ids.map((id, i) => [id, i]));
}
