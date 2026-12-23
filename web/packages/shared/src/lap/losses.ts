/** A stretch of the lap, as positions in the grid, and the seconds lost across it. */
export interface Loss {
  readonly from: number;
  readonly to: number;
  readonly seconds: number;
}

export interface LossOptions {
  readonly count: number;
  /** Smaller losses than this are not worth looking at. */
  readonly minimumSeconds: number;
  /** How much a stretch has to lose per lap fraction before it is worth including more of it. */
  readonly rate: number;
  /** The longest stretch to mark, as a lap fraction. A lap that is slow everywhere has no one place. */
  readonly longest: number;
  /** Grid positions no stretch may cross, such as where the driver brakes for the next corner. */
  readonly breaks?: readonly number[];
  /** Width of the smoothing, in grid steps. */
  readonly smoothing: number;
}

function smooth(values: Float64Array, width: number): Float64Array {
  const half = Math.floor(width / 2);

  return values.map((value, at) => {
    if (Number.isNaN(value)) {
      return Number.NaN;
    }

    let sum = 0;
    let count = 0;
    // The same distance on both sides, or a slope would be pulled inwards near the ends.
    const reach = Math.min(half, at, values.length - 1 - at);
    for (let i = at - reach; i <= at + reach; i++) {
      if (!Number.isNaN(values[i]!)) {
        sum += values[i]!;
        count++;
      }
    }

    return sum / count;
  });
}

/**
 * The stretches where the most time was lost, largest first.
 *
 * Each is the stretch with the largest loss after charging `rate` for its length, which is what keeps
 * it from growing over parts where nothing happens. They never overlap, never cross missing data or a break,
 * and are never longer than `longest`.
 */
export function largestLosses(delta: Float64Array, options: LossOptions): Loss[] {
  const smoothed = smooth(delta, options.smoothing);
  const steps = delta.length - 1;
  const gain = Array.from(
    { length: steps },
    (_, i) => smoothed[i + 1]! - smoothed[i]! - options.rate / steps,
  );
  const longest = Math.max(1, Math.round(options.longest * steps));
  const breaks = new Set(options.breaks);
  const losses: Loss[] = [];

  while (losses.length < options.count) {
    let best = 0;
    let from = -1;
    let to = -1;

    for (let start = 0; start < steps; start++) {
      let sum = 0;
      for (let i = start; i < Math.min(steps, start + longest); i++) {
        if (i > start && breaks.has(i)) {
          break;
        }

        sum += gain[i]!;
        // Also stops at missing data. A stretch that has won time back starts better further on.
        if (!(sum > 0)) {
          break;
        }

        if (sum > best) {
          best = sum;
          from = start;
          to = i + 1;
        }
      }
    }

    if (from < 0) {
      break;
    }

    const seconds = delta[to]! - delta[from]!;
    if (seconds >= options.minimumSeconds) {
      losses.push({ from, to, seconds });
    } else if (best < options.minimumSeconds) {
      break;
    }

    gain.fill(Number.NaN, from, to);
  }

  return losses.sort((a, b) => b.seconds - a.seconds);
}
