/**
 * How many bins one lap is divided into, across normalised lap progress.
 *
 * **This is what makes a lap comparison possible without a track map.** The wire carries
 * `trackPositionFraction`, 0 at the line and 1 back at it, so a lap can be indexed by *where the car
 * is* rather than by when a sample happened to arrive. Two laps then line up bin for bin, however
 * differently they were driven — no circuit geometry, no corner definitions, nothing for anyone to
 * maintain per track. That constraint is the whole reason this milestone's charts are buildable.
 *
 * A thousand bins is about ten metres on a five-kilometre lap, which is finer than the difference
 * any driver can act on and coarse enough that a lap is a few tens of kilobytes.
 */
export const LAP_BINS = 1000;

/**
 * One lap, sampled across lap progress rather than across time.
 *
 * Each bin holds the elapsed time at which the car reached that point of the lap. A delta between
 * two laps is then a subtraction bin by bin, and the answer is in seconds gained or lost at every
 * point of the circuit — which is the chart a driver actually wants, and the one the handover this
 * milestone came from rates highest.
 *
 * Bins never visited stay NaN, so a lap joined halfway through has holes rather than a fabricated
 * first sector. That is also what makes {@link isComplete} answerable, and a lap that cannot answer
 * it must never become a reference.
 */
export class LapTrace {
  /** Elapsed lap time at each bin, NaN where the car was never observed. */
  private readonly elapsed = new Float32Array(LAP_BINS).fill(Number.NaN);
  private filled = 0;

  /** The lap this is recording. */
  constructor(readonly lapNumber: number) {}

  /**
   * The furthest bin written so far, used to refuse a fraction that has gone backwards.
   *
   * A lap that wrapped without the lap counter incrementing yet — which happens, because the two
   * arrive in the same frame only by luck — would otherwise write its first metres over the last
   * ones and leave a lap that is a blend of two. Refusing anything behind the high-water mark is
   * cheaper and more certain than trying to detect the wrap.
   */
  private highWaterBin = -1;

  /** How many bins hold a reading. */
  get sampleCount(): number {
    return this.filled;
  }

  /**
   * Whether this lap was observed from the line to the line.
   *
   * Not every bin — a 60 Hz sample of a fast straight genuinely skips bins, and demanding all
   * thousand would disqualify every lap ever driven. What matters is that the lap was being watched
   * for its whole length, which the first and last bins answer.
   */
  isComplete(): boolean {
    return !Number.isNaN(this.elapsed[0]!) && !Number.isNaN(this.elapsed[LAP_BINS - 1]!);
  }

  /**
   * Records where the car was, and how long the lap had taken to get there.
   *
   * Silently ignores a fraction outside 0..1 or behind the high-water mark — see
   * {@link highWaterBin}.
   */
  push(fraction: number, elapsedSeconds: number): void {
    if (!Number.isFinite(fraction) || fraction < 0 || fraction > 1) {
      return;
    }

    const bin = Math.min(LAP_BINS - 1, Math.floor(fraction * LAP_BINS));
    if (bin < this.highWaterBin) {
      return;
    }

    this.highWaterBin = bin;

    if (Number.isNaN(this.elapsed[bin]!)) {
      this.filled++;
    }

    this.elapsed[bin] = elapsedSeconds;
  }

  /** Elapsed time at one bin, or NaN where the car was never seen. */
  elapsedAt(bin: number): number {
    return this.elapsed[bin] ?? Number.NaN;
  }

  /**
   * This lap's time against a reference, bin by bin, as seconds gained (negative) or lost.
   *
   * NaN wherever either lap has no reading, so the chart draws a hole rather than a delta computed
   * against a time nobody set. Written into a caller-supplied array for the usual reason: this is
   * read from a paint loop.
   */
  deltaTo(reference: LapTrace, into?: Float64Array<ArrayBuffer>): Float64Array<ArrayBuffer> {
    const out = into && into.length === LAP_BINS ? into : new Float64Array(LAP_BINS);

    for (let bin = 0; bin < LAP_BINS; bin++) {
      out[bin] = this.elapsed[bin]! - reference.elapsed[bin]!;
    }

    return out;
  }
}
