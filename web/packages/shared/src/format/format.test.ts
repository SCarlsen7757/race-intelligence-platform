import { describe, expect, it } from 'vitest';
import { formatAge, formatLapTime, formatSector, formatValue, NOT_REPORTED, tone } from './format';

describe('formatLapTime', () => {
  it('shows minutes when the lap is over a minute', () => {
    expect(formatLapTime(102_456)).toBe('1:42.456');
  });

  it('omits minutes under a minute', () => {
    expect(formatLapTime(42_100)).toBe('42.100');
  });

  it('pads the seconds so times line up in a column', () => {
    expect(formatLapTime(63_000)).toBe('1:03.000');
  });

  it('never has 60 seconds', () => {
    expect(formatLapTime(119_999.7)).toBe('2:00.000');
    expect(formatLapTime(59_999.6)).toBe('1:00.000');
  });
});

describe('a value around zero', () => {
  it('has no sign when it is rounded to nothing', () => {
    expect([-0.3, -2, 2].map((value) => formatValue(value, 0))).toEqual(['0', '\u22122', '2']);
  });

  it('is neither lost nor won when no difference is shown', () => {
    expect([0.0004, -0.0004, 0.001, -0.0005].map(tone)).toEqual([
      undefined,
      undefined,
      'lost',
      'won',
    ]);
  });
});

/**
 * The sentinel discipline the whole platform runs on, at the point where a person acts on it. A
 * time the simulator did not report must never render as a number — "0.000" is not a smaller
 * version of "unknown", it is a different and confident claim.
 */
describe('missing values', () => {
  it.each([
    ['formatLapTime', formatLapTime],
    ['formatSector', formatSector],
  ])('%s renders null and undefined as not-reported', (_name, format) => {
    expect(format(null)).toBe(NOT_REPORTED);
    expect(format(undefined)).toBe(NOT_REPORTED);
  });

  it('renders a negative sentinel that slipped through as not-reported, not as a negative time', () => {
    expect(formatLapTime(-1)).toBe(NOT_REPORTED);
    expect(formatSector(-1)).toBe(NOT_REPORTED);
  });
});

describe('formatAge', () => {
  const now = Date.parse('2026-08-16T12:00:00Z');

  it.each([
    ['2026-08-16T11:59:58Z', 'now'],
    ['2026-08-16T11:59:30Z', '30s ago'],
    ['2026-08-16T11:55:00Z', '5m ago'],
    ['2026-08-16T10:00:00Z', '2h ago'],
  ])('renders %s as %s', (timestamp, expected) => {
    expect(formatAge(timestamp, now)).toBe(expected);
  });

  it('does not render a clock skew as a negative age', () => {
    expect(formatAge('2026-08-16T12:00:05Z', now)).toBe('now');
  });
});
