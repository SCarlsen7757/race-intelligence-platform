/**
 * How many focus frames the trace buffers keep.
 *
 * At 60 Hz this is thirty seconds — long enough to see the whole braking, turn-in and exit of a
 * corner, and to compare the last few. Ring buffers, so memory is flat no matter how
 * long a session runs; a growing array would be a slow leak over a two-hour race.
 */
export const TRACE_CAPACITY = 1800;

/** A fixed-size ring of numbers, written every frame and read once per paint. */
export class TraceBuffer {
  private readonly values: Float32Array;
  private writeIndex = 0;
  private filled = 0;
  private pushCount = 0;

  constructor(capacity: number = TRACE_CAPACITY) {
    this.values = new Float32Array(capacity);
  }

  get length(): number {
    return this.filled;
  }

  /**
   * How many values have ever been pushed.
   *
   * A paint loop cannot use `length` to tell whether there is anything new to draw — it plateaus
   * the moment the ring is full, and a chart keyed on it would freeze an hour into a stint. This
   * never stops moving, so it is what a loop that only wants to repaint on new data should watch.
   */
  get version(): number {
    return this.pushCount;
  }

  push(value: number): void {
    this.values[this.writeIndex] = value;
    this.writeIndex = (this.writeIndex + 1) % this.values.length;
    if (this.filled < this.values.length) {
      this.filled++;
    }
    this.pushCount++;
  }

  clear(): void {
    this.writeIndex = 0;
    this.filled = 0;
    this.pushCount = 0;
  }

  /** The most recently pushed value, or NaN when nothing has been pushed yet. */
  last(): number {
    if (this.filled === 0) {
      return Number.NaN;
    }

    const index = (this.writeIndex - 1 + this.values.length) % this.values.length;
    return this.values[index]!;
  }

  /**
   * Copies the ring out in oldest-to-newest order.
   *
   * Into a caller-supplied array when given one, because the chart re-reads this every animation
   * frame and allocating a fresh array 60 times a second is exactly the garbage this design
   * exists to avoid.
   */
  toArray(into?: Float64Array<ArrayBuffer>): Float64Array<ArrayBuffer> {
    const out = into && into.length === this.filled ? into : new Float64Array(this.filled);
    const start = this.filled === this.values.length ? this.writeIndex : 0;

    for (let i = 0; i < this.filled; i++) {
      out[i] = this.values[(start + i) % this.values.length]!;
    }

    return out;
  }

  /**
   * Copies the ring out in the shape a chart understands, turning every NaN into null.
   *
   * **This is what makes "absent is not zero" true on screen and not only in memory.** uPlot decides
   * where a line breaks by testing values against `null`, and a NaN passes that test as a number:
   * it is drawn, `lineTo` silently ignores the non-finite coordinate, and the path carries on from
   * the previous point to the next one. The result is a confident straight line across data that
   * was never captured — the exact reading `spanGaps: false` is set everywhere to prevent, quietly
   * not working. There is no NaN handling anywhere in the library to lean on instead.
   *
   * A plain array rather than a typed one, because that is the only shape that can hold the null.
   * It is still reused between paints — only the contents are written — so the paint loops keep
   * allocating nothing, which is the constraint the whole ring-buffer design exists to satisfy.
   */
  toNullableArray(into?: (number | null)[]): (number | null)[] {
    const out = into && into.length === this.filled ? into : new Array<number | null>(this.filled);
    const start = this.filled === this.values.length ? this.writeIndex : 0;

    for (let i = 0; i < this.filled; i++) {
      const value = this.values[(start + i) % this.values.length]!;
      out[i] = Number.isNaN(value) ? null : value;
    }

    return out;
  }
}
