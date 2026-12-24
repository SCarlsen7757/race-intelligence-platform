import { describe, expect, it } from 'vitest';
import type { PitWindowState } from '../live/contracts';
import { formatPitWindow } from './formatPitWindow';

const said = (more: Partial<PitWindowState> = {}) =>
  formatPitWindow({ status: 'Open', start: 12, end: 20, unit: 'Laps', ...more });

describe('the pit window', () => {
  it('is said in the unit of the session', () => {
    expect(said()).toBe('Pit window open, lap 12 to lap 20');
    expect(said({ status: 'Closed', unit: 'Minutes', start: 25, end: 40 })).toBe(
      'Pit window closed, minute 25 to minute 40',
    );
  });

  it('is still open while the car stands in its box', () => {
    expect(said({ status: 'Stopped' })).toBe('Pit window open, lap 12 to lap 20');
  });

  it('is over when the stop is made', () => {
    expect(said({ status: 'Completed' })).toBe('Mandatory stop served');
  });

  it('is not there without a mandatory stop', () => {
    expect(formatPitWindow(null)).toBeNull();
    expect(said({ status: 'Unavailable' })).toBeNull();
    expect(said({ status: 'Disabled' })).toBeNull();
  });

  it('has no number that could be laps or minutes', () => {
    expect(said({ unit: 'Unknown' })).toBe('Pit window open');
    expect(said({ start: null })).toBe('Pit window open, lap 20');
  });
});
