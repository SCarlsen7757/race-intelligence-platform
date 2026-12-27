import { describe, expect, it } from 'vitest';
import type { StoredLap } from '@race-intelligence/shared/history/contracts.ts';
import { drawnOf, readFuelCost, stintPaces, USUAL_FUEL_COST } from './pace';
import { samplesOf } from './storedSamples';

const STEPS = 10;
const LAST = 21;
/** Stopped at the end of lap 10 for new tyres and more fuel. */
const isBefore = (at: number) => at < 11.05;
const age = (at: number) => (isBefore(at) ? at - 1 : at - 11);
const fuelAt = (at: number) => (isBefore(at) ? 60 - 2.5 * (at - 1) : 50 - 2.5 * (at - 11));

/** Two stints with a known loss: 0.05 s and then 0.09 s for every lap on the tyres. */
const samples = (change: (at: number) => Record<string, number | null> = () => ({})) => {
  const steps = Array.from({ length: LAST * STEPS }, (_, i) => 1 + i / STEPS);
  const rows = steps.map((at): Record<string, number | null> => ({
    trackPositionFraction: at % 1,
    tyreWearFl: 0.01 * age(at),
    fuelLeft: fuelAt(at),
    ...change(at),
  }));
  return samplesOf([
    {
      trend: {
        lapNumbers: steps.map(Math.floor),
        channels: Object.fromEntries(
          Object.keys(rows[0]!).map((name) => [name, rows.map((row) => row[name]!)]),
        ),
      },
      known: new Set(steps.map(Math.floor)),
    },
  ]);
};
const lapsWith = (cost: number, change: (lap: number) => Partial<StoredLap> = () => ({})) =>
  Array.from({ length: LAST - 1 }, (_, i): StoredLap => {
    const lapNumber = i + 1;
    const lost = lapNumber <= 10 ? 50 * age(lapNumber) : 90 * age(lapNumber);
    const slow = [1, 10, 11].includes(lapNumber) ? 3000 : 0;
    const tank = 1 + (cost / 100) * (fuelAt(lapNumber + 0.5) / 10);
    return {
      lapNumber,
      lapTimeMs: (100_000 + lost) * tank + slow,
      isValid: true,
      ...change(lapNumber),
    };
  });

describe('the pace of a stint', () => {
  it('is without what the fuel does to it, and has what the tyres cost', () => {
    const [first, second] = stintPaces(samples(), lapsWith(0.15), [], 0.15);

    expect(first!.laps.map(({ lap }) => lap)).toEqual([2, 3, 4, 5, 6, 7, 8, 9]);
    expect(first!.line!.perLapMs).toBeCloseTo(50, 1);
    // From 100.05 s on lap 2 to 100.4 s on lap 9.
    expect(first!.paceMs).toBeCloseTo(100_225, 0);
    expect(first!.line!.variesMs).toBeCloseTo(0, 1);
    expect([second!.from, second!.to]).toEqual([11, 21]);
    expect(second!.line!.perLapMs).toBeCloseTo(90, 1);
  });

  it('seems to lose less when the fuel is said to cost nothing', () => {
    const [first] = stintPaces(samples(), lapsWith(0.15), [], 0);

    // 2.5 litres for each lap, at 0.15 s for every ten.
    expect(first!.line!.perLapMs).toBeCloseTo(50 - 37.5, 0);
  });

  it('does not change with a few laps that went wrong', () => {
    const laps = lapsWith(0.15, (lap) =>
      lap === 4 || lap === 8 ? { lapTimeMs: 104_000 } : lap === 6 ? { isValid: false } : {},
    );
    const [first] = stintPaces(samples(), laps, [], 0.15);

    expect(first!.laps).toHaveLength(7);
    expect(first!.line!.perLapMs).toBeCloseTo(50, 0);
  });

  it('says between which values the loss likely is, closer with more laps', () => {
    // A driver who is up to half a second off, but not more and more so.
    const laps = lapsWith(0.15, (lap) => ({
      lapTimeMs:
        (100_000 +
          50 * (lap <= 10 ? age(lap) : 2 * age(lap)) +
          [500, -400, 0, 300, -500][lap % 5]!) *
        (1 + (0.15 / 100) * (fuelAt(lap + 0.5) / 10)),
    }));
    const [first, second] = stintPaces(samples(), laps, [], 0.15).map(({ line }) => line!);

    expect(first!.likelyMs[0]).toBeLessThan(50);
    expect(first!.likelyMs[1]).toBeGreaterThan(50);
    expect(second!.likelyMs[0]).toBeLessThan(100);
    expect(second!.likelyMs[1]).toBeGreaterThan(100);
    const [wide, close] = [first!, second!].map(({ likelyMs: [least, most] }) => most - least);
    expect(close).toBeLessThan(wide!);
  });

  it('has no line with fewer than five laps, but the pace', () => {
    const laps = lapsWith(0.15).filter(({ lapNumber }) => lapNumber > 5);
    const [first] = stintPaces(samples(), laps, [], 0.15);

    expect(first!.laps).toHaveLength(4);
    expect(first!.line).toBeNull();
    expect(first!.paceMs).not.toBeNull();
  });

  it('has a line with five, and none of them in the pits', () => {
    const laps = lapsWith(0.15).filter(({ lapNumber }) => lapNumber > 4);
    expect(stintPaces(samples(), laps, [], 0.15)[0]!.line).not.toBeNull();

    // It drove through the pits on two of them, with nothing new.
    const [first] = stintPaces(samples(), lapsWith(0.15), [5, 6], 0.15);
    expect(first!.laps.map(({ lap }) => lap)).toEqual([2, 3, 4, 7, 8, 9]);
  });

  it('has the numbers that somebody else gets for the same laps', () => {
    // Laps 2 to 9. Worked out separately: the range goes from the 3rd to the 26th of the 28 slopes.
    const times = [100_000, 100_300, 100_100, 100_400, 100_200, 100_700, 100_500, 100_600];
    const laps = lapsWith(0, (lap) => ({ lapTimeMs: times[lap - 2] ?? 200_000 }));
    const [first] = stintPaces(samples(), laps, [], 0);
    const { perLapMs, likelyMs, variesMs, startMs } = first!.line!;

    expect(perLapMs).toBeCloseTo(84.524, 2);
    expect(likelyMs).toEqual([-200, 300]);
    expect(startMs).toBeCloseTo(99_835.119, 2);
    expect(variesMs).toBeCloseTo(107.738, 2);
  });

  it('reads the fuel between two samples, and not from another lap', () => {
    const uneven = (steps: readonly number[]) =>
      samplesOf([
        {
          trend: {
            lapNumbers: steps.map(Math.floor),
            channels: {
              trackPositionFraction: steps.map((at) => at % 1),
              fuelLeft: steps.map((at) => 100 - 10 * at),
            },
          },
          known: new Set(steps.map(Math.floor)),
        },
      ]);
    const laps = [2, 3, 4].map((lapNumber) => ({ lapNumber, lapTimeMs: 100_000, isValid: true }));
    // 65 litres in the middle of lap 3. There is nothing after the middle of lap 4.
    const steps = [1.1, 1.9, 2.1, 2.5, 2.8, 3.2, 3.9, 4.1, 4.3, 5.1, 5.9, 6.1];
    const [stint] = stintPaces(uneven(steps), laps, [], 1);

    expect(stint!.laps.map(({ lap }) => lap)).toEqual([2, 3]);
    expect(stint!.laps[0]!.ms).toBeCloseTo(100_000 / 1.075, 3);
    expect(stint!.laps[1]!.ms).toBeCloseTo(100_000 / 1.065, 3);
  });

  it('is drawn as a dot for each lap, and a line for each stint with nothing between them', () => {
    const { dots, line } = drawnOf(stintPaces(samples(), lapsWith(0.15), [], 0.15));

    expect(Array.from(dots.laps).slice(0, 3)).toEqual([2.5, 3.5, 4.5]);
    expect(dots.laps).toHaveLength(8 + 9);
    expect(line.laps).toEqual([2.5, 9.5, Number.NaN, 12.5, 20.5, Number.NaN]);
    expect(line.values[0]).toBeCloseTo(100_050, 0);
    expect(line.values[1]).toBeCloseTo(100_400, 0);
    expect(line.values[3]).toBeCloseTo(100_090, 0);
  });

  it('is not known without the fuel, unless that is said to cost nothing', () => {
    const unknown = samples(() => ({ fuelLeft: null }));
    expect(stintPaces(unknown, lapsWith(0), [], 0)[0]!.line).not.toBeNull();

    const paces = stintPaces(
      samples(() => ({ fuelLeft: null })),
      lapsWith(0),
      [],
      0.15,
    );
    expect(paces.flatMap(({ laps }) => laps)).toEqual([]);

    // A session that does not use any has nothing to correct.
    const [first] = stintPaces(
      samples(() => ({ fuelLeft: 0 })),
      lapsWith(0),
      [],
      0.15,
    );
    expect(first!.line!.perLapMs).toBeCloseTo(50, 1);
  });
});

it('takes a fuel cost from the address only when it makes sense', () => {
  expect(['0', '0.2', '1'].map(readFuelCost)).toEqual([0, 0.2, 1]);
  for (const text of [undefined, '', ' ', 'x', '-0.1', '1.1', 'NaN', 'Infinity']) {
    expect(readFuelCost(text)).toBe(USUAL_FUEL_COST);
  }
});
