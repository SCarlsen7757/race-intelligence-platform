import { describe, expect, it } from 'vitest';
import type { StoredTrend } from '@race-intelligence/shared/history/contracts.ts';
import { CHANNELS, HIGHEST } from './CarHistory';
import { BRAKE_TEMPERATURE } from './wheelCharts';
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

/** The history with every lap of it, or only some. */
const drivenOf = (trend: StoredTrend, laps = [1, 2, 3, 4, 5, 6]) =>
  samplesOf([{ trend, known: new Set(laps) }]);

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
    const samples = drivenOf(trend());
    const now = upTo(samples, 3);

    expect(now.laps[now.count - 1]).toBeCloseTo(3.95, 1);
    expect(now.services).toEqual([]);
    expect(upTo(samples, 6).services).toHaveLength(1);
  });

  it('knows what a lap took from the tank, but not when it was filled up', () => {
    const used = fuelByLap(drivenOf(trend()));

    // Lap 6 was not finished. The first lap is measured from the first sample and not from the line.
    expect([...used.keys()]).toEqual([1, 2, 3, 5]);
    expect(used.get(2)).toBeCloseTo(2);
    expect(used.get(5)).toBeCloseTo(2.5);
    expect(fuelByLap(drivenOf(trend(() => ({ fuelLeft: 0 }))))).toEqual(new Map());
    expect(fuelByLap(drivenOf(trend(() => ({ fuelLeft: null }))))).toEqual(new Map());
  });

  it('does not show another lap for one without positions', () => {
    const samples = drivenOf(trend((at) => (at < 2 ? { trackPositionFraction: null } : {})));

    const now = upTo(samples, 1);
    expect(now.channels.fuelLeft[now.count - 1]).toBeNaN();
    expect(now.channels.tyreWearFl[now.count - 1]).toBeNaN();
  });

  it('has only the laps that the page knows of', () => {
    expect(drivenOf(trend(), [1, 2]).laps.at(-1)).toBeLessThan(3);
  });

  it('knows what a lap took when only the tyres were changed on it', () => {
    const used = fuelByLap(drivenOf(trend((at) => ({ fuelLeft: 40 - 2 * at }))));

    expect(used.get(4)).toBeCloseTo(2);
  });

  it('leaves out a lap that was filled up little by little, and one that was not seen from the line', () => {
    const slowly = (at: number) => ({
      fuelLeft: 40 - 2 * at + (at < 3.2 ? 0 : 4 * (Math.min(at, 3.4) - 3.2)),
    });
    expect([...fuelByLap(drivenOf(trend(slowly))).keys()]).toEqual([1, 2, 4, 5]);

    const late = (at: number) => (at < 1.09 ? { trackPositionFraction: null } : {});
    expect([...fuelByLap(drivenOf(trend(late))).keys()]).toEqual([2, 3, 5]);
  });

  it('is still on the lap when it is on the line at the end of it', () => {
    const samples = drivenOf(
      trend((at) =>
        at >= 3 && at < 4
          ? { trackPositionFraction: null }
          : at > 2.97 && at < 3
            ? { trackPositionFraction: 1 }
            : {},
      ),
    );
    const at = (lap: number) => {
      const now = upTo(samples, lap);
      return now.channels.fuelLeft[now.count - 1];
    };

    expect(at(2)).toBeCloseTo(26.05);
    expect(at(3)).toBeNaN();
  });

  it('has no numbers for the only lap when little of it was driven', () => {
    const samples = drivenOf(
      trend((at) => (at > 1.2 ? { trackPositionFraction: null } : { brakeTempFl: 90 })),
    );
    const windows = [{ corner: 0, brakeColdCelsius: 275 }];

    expect(
      BRAKE_TEMPERATURE.read('Fl', 0, { samples, windows, finish: null, lap: 1 }),
    ).toMatchObject({ now: '\u2014', state: null });
  });

  it('does not count what a lap that is missing took', () => {
    const used = fuelByLap(drivenOf(trend(), [1, 3, 4, 5, 6]));

    expect([...used.keys()]).toEqual([5]);
  });

  it('has the working range of the tyre that was on', () => {
    const samples = drivenOf(trend());
    const windows = [
      { corner: 0, compound: 2, tyreHotCelsius: 95 },
      { corner: 0, compound: 4, tyreHotCelsius: 110 },
      { corner: 2, tyreHotCelsius: 100 },
    ];

    expect(windowsOn(windows, upTo(samples, 3))).toEqual([windows[0], windows[2]]);
    expect(windowsOn(windows, upTo(samples, 5))).toEqual([windows[1], windows[2]]);
  });

  it('warns of a hot brake only on the lap that it was hot on', () => {
    // Hot at the very end of lap 2, which is less than a lap before the end of lap 3.
    const samples = drivenOf(trend((at) => ({ brakeTempFl: at > 2.9 && at < 3 ? 900 : 500 })));
    const windows = [{ corner: 0, brakeColdCelsius: 275, brakeHotCelsius: 825 }];
    const read = (lap: number) =>
      BRAKE_TEMPERATURE.read('Fl', 0, { samples: upTo(samples, lap), windows, finish: null, lap });

    expect(read(2)).toMatchObject({ now: '900', state: 'Hot' });
    expect(read(3)).toMatchObject({ now: '500', state: null });
  });
});

describe('the stints of a stored car', () => {
  it('are between new tyres, with what a lap took of them', () => {
    const [first, second, ...more] = stintsOf(drivenOf(trend()), LAPS);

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
    const stints = stintsOf(drivenOf(trend(none)), LAPS);

    expect(stints).toHaveLength(1);
    expect(stints[0]).toMatchObject({
      from: 1,
      to: 6,
      fuelPerLap: null,
      wearPerLap: [null, null, null, null],
    });
  });

  it('are only on laps that the page knows of', () => {
    const before = (at: number) => ({
      tyreWearFl: at < 3.95 ? 0.02 * (at - 1) : 0,
      tyreWearRr: null,
      fuelLeft: null,
    });
    const stints = stintsOf(drivenOf(trend(before), [1, 2, 3]), LAPS);

    expect(stints.map(({ from, to }) => [from, to])).toEqual([[1, 3]]);
  });

  it('measures wear only where it was reported', () => {
    const late = (at: number) => ({ tyreWearFl: at < 3 ? null : 0.02 * (at - 1), fuelLeft: null });
    const once = (at: number) => ({ tyreWearFl: at === 3 ? 0.02 : null, fuelLeft: null });
    const wearOf = (change: typeof late) =>
      stintsOf(drivenOf(trend((at) => ({ ...change(at), tyreWearRr: null }))), LAPS)[0]!
        .wearPerLap[0];

    expect(wearOf(late)).toBeCloseTo(0.02);
    expect(wearOf(once)).toBeNull();
  });

  it('belong to the next lap when the box is before the line', () => {
    const before = (at: number) => {
      const since = at < 3.95 ? at - 1 : at - 3.95;
      return { tyreWearFl: 0.02 * since, tyreWearRr: null, fuelLeft: null };
    };
    const stints = stintsOf(drivenOf(trend(before)), LAPS);

    expect(stints.map(({ from, to }) => [from, to])).toEqual([
      [1, 3],
      [4, 6],
    ]);
  });
});
