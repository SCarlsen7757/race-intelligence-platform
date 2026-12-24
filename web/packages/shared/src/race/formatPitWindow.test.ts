import { describe, expect, it } from 'vitest';
import type { PitWindowState } from '../live/contracts';
import { formatPitWindow } from './formatPitWindow';

const said = (more: Partial<PitWindowState> = {}, served = false) =>
  formatPitWindow({ status: 'Open', start: 12, end: 20, unit: 'Laps', ...more }, served);

describe('the pit window', () => {
  it('is said in the unit of the session', () => {
    expect(said()).toBe('Pit window open, lap 12 to lap 20');
    expect(said({ status: 'Closed', unit: 'Minutes', start: 25, end: 40 })).toBe(
      'Pit window closed, minute 25 to minute 40',
    );
  });

  it.each(['Unknown', 'Closed', 'Open'] as const)(
    'is over for a car that has stopped (%s)',
    (status) => {
      expect(said({ status }, true)).toBe('Mandatory stop served');
    },
  );

  it('is not said to be open or closed when nobody knows', () => {
    expect(said({ status: 'Unknown' })).toBe('Pit window, lap 12 to lap 20');
    expect(said({ status: 'Unknown', unit: 'Unknown' })).toBeNull();
  });

  it('is not there without a mandatory stop', () => {
    expect(formatPitWindow(null, false)).toBeNull();
    expect(formatPitWindow(null, true)).toBeNull();
  });

  it('has no number that could be laps or minutes', () => {
    expect(said({ unit: 'Unknown' })).toBe('Pit window open');
    expect(said({ start: null })).toBe('Pit window open, lap 20');
  });
});
