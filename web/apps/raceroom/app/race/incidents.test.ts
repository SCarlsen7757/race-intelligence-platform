import { describe, expect, it } from 'vitest';
import { toIncidentCount, toIncidentLimit } from './incidents';

describe('toIncidentCount', () => {
  /**
   * An absent count is the simulator saying it has no reading, not the driver having none. The
   * connector already turns `-1` into an absence; the guard stays because it costs nothing on a
   * number a panel renders.
   */
  it('reads an unreported count as no reading', () => {
    expect(toIncidentCount(undefined)).toBeNull();
    expect(toIncidentCount(-1)).toBeNull();
    expect(toIncidentCount(Number.NaN)).toBeNull();
  });

  /** A clean sheet is a real answer, and the one most worth being sure about. */
  it('keeps zero as a real count', () => {
    expect(toIncidentCount(0)).toBe(0);
    expect(toIncidentCount(4)).toBe(4);
  });
});

describe('toIncidentLimit', () => {
  /**
   * Zero is rejected where the count keeps it: a limit of nothing cannot be rendered (`4 / 0`) and
   * cannot be divided into, so there is no reading it usefully means.
   */
  it('treats an absent limit and a zero limit alike', () => {
    expect(toIncidentLimit(-1)).toBeNull();
    expect(toIncidentLimit(0)).toBeNull();
    expect(toIncidentLimit(undefined)).toBeNull();
    expect(toIncidentLimit(Number.NaN)).toBeNull();
  });

  it('keeps a reported limit', () => {
    expect(toIncidentLimit(10)).toBe(10);
  });
});
