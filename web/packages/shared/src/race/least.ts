/** The lowest of those that are known. */
export const least = (...values: readonly (number | null | undefined)[]): number | null =>
  values.reduce<number | null>(
    (lowest, value) => (value == null || (lowest !== null && lowest <= value) ? lowest : value),
    null,
  );
