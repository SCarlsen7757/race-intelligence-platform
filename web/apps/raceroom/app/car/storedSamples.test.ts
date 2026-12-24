import { describe, expect, it } from 'vitest';
import type { StoredTrend } from '@race-intelligence/shared/history/contracts.ts';
import { CHANNELS, HIGHEST } from './CarHistory';
import { fuelByLap, samplesOf, stintsOf, TREND_CHANNELS, upTo, windowsOn } from './storedSamples';

const STEPS = 40;

/** Six laps with new tyres and fuel at the beginning of lap 4, seen a little after the line. */
function trend(change: (at: number) => Record<string, number | null> = () => ({})): StoredTrend {
  const steps = Array.from({ length: 6 * STEPS }, (_, i) => 1 + i / STEPS);
  const rows = steps.map((at): Record<string, number | null> => {
    const since = at < 4.05 ? at - 1 : at - 4.05;
    return {
      trackPositionFraction: at - Math.floor(at),
      tyreWearFl: 0.02 * since,
      tyreWearRr: at < 4.05 ? 0.01 * since : 0.03 * since,
      tyreTempFlMiddle: at < 4.05 ? 80 : 90,
      fuelLeft: at < 4.05 ? 30 - 2 * since : 40 - 2.5 * since,
      tyreSubtypeFront: at < 4.05 ? 2 : 4,
      ...change(at),
    };
  });

  return {
    lapNumbers: steps.map((at) => Math.floor(at)),
    channels: Object.fromEntries(
      Object.keys(rows[0]!).map((name) => [name, rows.map((row) => row[name]!)]),
    ),
  };
}

const LAPS = [95, 90, 97, 99, 88, 87].map((seconds, i) => ({
  lapNumber: i + 1,
  lapTimeMs: seconds * 1000,
  isValid: true,
}));

describe('a stored car', () => {
  it('asks for everything the charts have, and once', () => {
    const all = [...TREND_CHANNELS, ...HIGHEST];
    expect(new Set(all).size).toBe(all.length);
    expect(all).toEqual(expect.arrayContaining([...CHANNELS]));
    expect(HIGHEST).toHaveLength(9);
  });

  it('is how it was at the end of the chosen lap', () => {
    const samples = samplesOf(trend());
    const now = upTo(samples, 3);

    expect(now.laps[now.count - 1]).toBeCloseTo(3.95, 1);
    expect(now.services).toEqual([]);
    expect(upTo(samples, 6).services).toHaveLength(1);
  });

  it('knows what a lap took from the tank, but not when it was filled up', () => {
    const used = fuelByLap(samplesOf(trend()));

    // Lap 6 was not finished. The first lap is measured from the first sample and not from the line.
    expect([...used.keys()]).toEqual([1, 2, 3, 5]);
    expect(used.get(2)).toBeCloseTo(2);
    expect(used.get(5)).toBeCloseTo(2.5);
    expect(fuelByLap(samplesOf(trend(() => ({ fuelLeft: 0 }))))).toEqual(new Map());
    expect(fuelByLap(samplesOf(trend(() => ({ fuelLeft: null }))))).toEqual(new Map());
  });

  it('has the working range of the tyre that was on', () => {
    const samples = samplesOf(trend());
    const windows = [
      { corner: 0, compound: 2, tyreHotCelsius: 95 },
      { corner: 0, compound: 4, tyreHotCelsius: 110 },
      { corner: 2, tyreHotCelsius: 100 },
    ];

    expect(windowsOn(windows, upTo(samples, 3))).toEqual([windows[0], windows[2]]);
    expect(windowsOn(windows, upTo(samples, 5))).toEqual([windows[1], windows[2]]);
  });
});

describe('the stints of a stored car', () => {
  it('are between new tyres, with what a lap took of them', () => {
    const [first, second, ...more] = stintsOf(samplesOf(trend()), LAPS);

    expect(more).toEqual([]);
    expect([first!.from, first!.to, second!.from, second!.to]).toEqual([1, 3, 4, 6]);
    // Not lap 1 from the grid, 3 into the pits or 4 out of them.
    expect([first!.paceMs, second!.paceMs]).toEqual([90_000, 87_500]);
    expect(first!.fuelPerLap).toBeCloseTo(2);
    expect(second!.fuelPerLap).toBeCloseTo(2.5);
    expect(first!.wearPerLap).toEqual([expect.closeTo(0.02), null, null, expect.closeTo(0.01)]);
    expect(second!.wearPerLap[3]).toBeCloseTo(0.03);
    expect([first!.temperature[0], second!.temperature[0]]).toEqual([80, 90]);
  });

  it('is one without a stop, and leaves out what was not recorded', () => {
    const none = () => ({ tyreWearFl: null, tyreWearRr: null, fuelLeft: null });
    const stints = stintsOf(samplesOf(trend(none)), LAPS);

    expect(stints).toHaveLength(1);
    expect(stints[0]).toMatchObject({
      from: 1,
      to: 6,
      fuelPerLap: null,
      wearPerLap: [null, null, null, null],
    });
  });

  it('belong to the next lap when the box is before the line', () => {
    const before = (at: number) => {
      const since = at < 3.95 ? at - 1 : at - 3.95;
      return { tyreWearFl: 0.02 * since, tyreWearRr: null, fuelLeft: null };
    };
    const stints = stintsOf(samplesOf(trend(before)), LAPS);

    expect(stints.map(({ from, to }) => [from, to])).toEqual([
      [1, 3],
      [4, 6],
    ]);
  });
});
