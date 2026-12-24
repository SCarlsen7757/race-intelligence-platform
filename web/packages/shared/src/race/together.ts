/** The sum. Null when one of them is not known. */
export const together = (times: readonly (number | null)[]): number | null =>
  times.reduce<number | null>(
    (sum, time) => (sum === null || time === null ? null : sum + time),
    0,
  );
