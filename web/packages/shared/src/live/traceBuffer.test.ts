import { describe, expect, it } from 'vitest';
import { TraceBuffer } from './traceBuffer';

describe('TraceBuffer', () => {
  it('returns values oldest first', () => {
    const buffer = new TraceBuffer(4);
    buffer.push(1);
    buffer.push(2);
    buffer.push(3);

    expect([...buffer.toArray()]).toEqual([1, 2, 3]);
  });

  it('overwrites the oldest value once full, keeping memory flat', () => {
    const buffer = new TraceBuffer(3);
    for (const value of [1, 2, 3, 4, 5]) {
      buffer.push(value);
    }

    expect(buffer.length).toBe(3);
    expect([...buffer.toArray()]).toEqual([3, 4, 5]);
  });

  it('reuses a caller-supplied array so the paint loop allocates nothing', () => {
    const buffer = new TraceBuffer(4);
    buffer.push(1);
    buffer.push(2);

    const first = buffer.toArray();
    const second = buffer.toArray(first);

    expect(second).toBe(first);
  });

  /** What the pedal bars read: the newest sample, without copying the ring out to get it. */
  it('reports the newest value, wrapping included', () => {
    const buffer = new TraceBuffer(3);
    expect(Number.isNaN(buffer.last())).toBe(true);

    for (const value of [1, 2, 3, 4]) {
      buffer.push(value);
    }

    expect(buffer.last()).toBe(4);
  });

  /**
   * The mechanism a paint loop actually leans on: `length` plateaus once the ring is full, so a
   * loop keyed on it would never notice a stint's five-thousandth sample arriving. `version` keeps
   * counting regardless, which is what lets a guard tell "new sample" from "same sample again".
   */
  it('keeps counting past capacity in version, unlike length which plateaus', () => {
    const buffer = new TraceBuffer(3);
    expect(buffer.version).toBe(0);

    for (const value of [1, 2, 3, 4, 5]) {
      buffer.push(value);
    }

    expect(buffer.length).toBe(3);
    expect(buffer.version).toBe(5);
  });

  /**
   * The boundary where "absent is not zero" was being lost.
   *
   * uPlot decides where a line breaks by testing against `null`, and a NaN passes that test as a
   * number — so every gap the store carefully recorded was drawn as a confident line straight
   * across it. The rings were always right; the shape they were copied out in was not.
   */
  it('copies a gap out as null, so a chart can draw it as a break', () => {
    const buffer = new TraceBuffer(4);
    buffer.push(1);
    buffer.push(Number.NaN);
    buffer.push(0.5);

    expect(buffer.toNullableArray()).toEqual([1, null, 0.5]);
  });

  it('reuses a caller-supplied array for the nullable copy too, so the paint loop still allocates nothing', () => {
    const buffer = new TraceBuffer(4);
    buffer.push(1);
    buffer.push(2);

    const first = buffer.toNullableArray();
    const second = buffer.toNullableArray(first);

    expect(second).toBe(first);
  });

  it('keeps the gap in the right place after the ring has wrapped', () => {
    const buffer = new TraceBuffer(3);
    for (const value of [1, 2, Number.NaN, 4, 5]) {
      buffer.push(value);
    }

    expect(buffer.toNullableArray()).toEqual([null, 4, 5]);
  });

  it('resets version to zero on clear, along with length', () => {
    const buffer = new TraceBuffer(3);
    buffer.push(1);
    buffer.push(2);

    buffer.clear();

    expect(buffer.version).toBe(0);
  });
});
