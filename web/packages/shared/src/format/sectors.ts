export const SECTOR_COUNT = 3;

/**
 * How close two times have to be to count as the same time, in milliseconds.
 *
 * These are floats that made a round trip through the simulator, the wire and JSON. An exact
 * equality test would leave a genuine session best rendered as an ordinary time now and then,
 * which looks like a bug in the colouring rather than in the comparison.
 */
export const BEST_TOLERANCE_MS = 1;

/**
 * Cumulative splits into per-sector durations.
 *
 * The wire carries them cumulative — S3 is the whole lap — because that is the form the connector
 * normalised the simulator's two possible conventions into. A race engineer reads sectors
 * individually, so the subtraction happens here. A gap in the sequence stops it: a missing S2
 * makes S3 undeterminable, and inventing a number for it would be worse than showing nothing.
 */
export function toPerSector(cumulative: readonly (number | null)[]): (number | null)[] {
  const out: (number | null)[] = [];
  let previous = 0;

  for (let i = 0; i < SECTOR_COUNT; i++) {
    const value = cumulative[i];
    if (value == null || value < previous) {
      out.push(null);
      previous = Number.NaN;
      continue;
    }

    out.push(Number.isNaN(previous) ? null : value - previous);
    previous = value;
  }

  return out;
}
