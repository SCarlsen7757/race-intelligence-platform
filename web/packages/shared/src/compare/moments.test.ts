import { describe, expect, it } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { binsFor, inOrder, sharesOf } from './histogram';
import { endsBetween } from './Marking';
import { finderOf, momentsOf, readSelection, writeSelection } from './moments';
import type { Condition, SimLaps, TraceReader } from './simLaps';

const reader: TraceReader = {
  channels: ['time', 'place', 'across', 'up', 'pedal'],
  read: (columns, count) => {
    const of = (name: string) =>
      Float64Array.from({ length: count }, (_, at) => Number(columns[name]?.[at] ?? Number.NaN));
    return {
      time: of('time'),
      fraction: of('place'),
      lines: { across: of('across'), up: of('up'), pedal: of('pedal') },
      steps: {},
      calculated: [],
      ...(columns.taken !== undefined && { recorded: { time: of('taken') } }),
    };
  },
};
const PRESSED: Condition = {
  id: 'pressed',
  name: 'Pressed',
  about: '',
  reader,
  is:
    ({ lines }) =>
    (at) =>
      lines.pedal![at]! > 5,
};
const LAPS = {
  distributions: {
    charts: [
      {
        id: 'histogram-across',
        name: 'Across',
        rows: [{ key: 'across', name: 'Across', unit: 'km/h' }],
        reader,
      },
    ],
  },
  relations: {
    charts: [
      {
        id: 'scatter-both',
        name: 'Both',
        x: { name: 'Across', unit: 'km/h' },
        y: { name: 'Up', unit: 'g' },
        plots: [{ name: '', x: 'across', y: 'up' }],
        reader,
      },
      {
        id: 'scatter-pressed',
        name: 'Both when pressed',
        x: { name: 'Across', unit: 'km/h' },
        y: { name: 'Up', unit: 'g' },
        plots: [{ name: '', x: 'across', y: 'up' }],
        reader,
        when: { series: 'pedal', above: 5 },
      },
    ],
  },
} as unknown as Pick<SimLaps, 'distributions' | 'relations'>;

/** Ten samples a second, evenly along the lap. */
const lapOf = (channels: Record<string, (number | null)[]>, count = 10): StoredLapSamples => ({
  lapNumber: 1,
  sampleCount: count,
  channels: {
    time: Array.from({ length: count }, (_, i) => i / 10),
    place: Array.from({ length: count }, (_, i) => i / count),
    ...channels,
  },
});
const find = (text: string, samples: StoredLapSamples, condition: Condition | null = null) =>
  momentsOf(finderOf(LAPS, readSelection(text)!)!, condition, samples);

describe('what is marked, in the address', () => {
  it('comes back as it was, also without an end', () => {
    for (const selection of [
      { chart: 'histogram-across', index: 3, x: [-0.25, 12.5], y: null },
      { chart: 'scatter-both', index: 0, x: [-Infinity, 0.5], y: [-2, Infinity] },
    ] as const) {
      expect(readSelection(writeSelection(selection))).toEqual(selection);
    }
  });

  it('is nothing when it makes no sense', () => {
    for (const text of [
      undefined,
      '',
      'histogram-across',
      'histogram-across_0',
      'histogram-across_0_1',
      'histogram-across_x_1_2',
      'histogram-across_-1_1_2',
      'histogram-across_0_one_2',
      'scatter-both_0_1_2_3',
      '_0_1_2',
    ]) {
      expect(readSelection(text)).toBeNull();
    }
  });

  it('is nothing in a chart that is not there, or of the other kind', () => {
    for (const text of [
      'histogram-other_0_1_2',
      'histogram-across_1_1_2',
      'scatter-both_0_1_2',
      'histogram-across_0_1_2_3_4',
    ]) {
      expect(finderOf(LAPS, readSelection(text)!)).toBeNull();
    }
  });
});

describe('marked moments', () => {
  const across = [1, 2, 3, 4, 5, 5, 4, 3, 2, 1];

  it('are the samples with those values, and where they are on the lap', () => {
    const { marks, stretches, seconds } = find('histogram-across_0_3_5', lapOf({ across }));

    expect([...marks]).toEqual([0, 0, 1, 1, 0, 0, 1, 1, 0, 0]);
    expect(stretches.map((ends) => ends.map((end) => end.toFixed(1)))).toEqual([
      ['0.2', '0.4'],
      ['0.6', '0.8'],
    ]);
    expect(seconds).toBeCloseTo(0.4);
  });

  it('are all of them beyond an edge, but not those without a value', () => {
    const samples = lapOf({ across: [null, 900, 3, -900, ...Array<number>(6).fill(0)] });

    expect([...find('histogram-across_0_2_', samples).marks].slice(0, 4)).toEqual([0, 1, 1, 0]);
    expect([...find('histogram-across_0__2', samples).marks].slice(0, 4)).toEqual([0, 0, 0, 1]);
    expect(find('histogram-across_0__', samples).marks[0]).toBe(0);
  });

  it('have to be in both ranges of a box', () => {
    const samples = lapOf({ across, up: across.map((_, at) => at) });

    expect([...find('scatter-both_0_3_5_5_', samples).marks]).toEqual([
      0, 0, 0, 0, 0, 0, 1, 1, 0, 0,
    ]);
  });

  it('are only those that the chart shows, and that are chosen', () => {
    const pedal = [0, 0, 0, 100, 100, 100, 100, 0, 0, 0];
    const samples = lapOf({ across, up: across, pedal });

    expect([...find('scatter-pressed_0_3_5__', samples).marks]).toEqual([
      0, 0, 0, 1, 0, 0, 1, 0, 0, 0,
    ]);
    expect([...find('histogram-across_0_3_5', samples, PRESSED).marks]).toEqual([
      0, 0, 0, 1, 0, 0, 1, 0, 0, 0,
    ]);
  });

  it('do not last over a gap in the recording', () => {
    const time = [0, 0.1, 0.2, 0.3, 0.4, 5, 5.1, 5.2, 5.3, 5.4];
    const { stretches, seconds } = find(
      'histogram-across_0__',
      lapOf({ time, across: Array<number>(10).fill(1) }),
    );

    expect(stretches).toHaveLength(2);
    expect(seconds).toBeCloseTo(0.8);
  });

  it('do not last over a gap that only shows in when the samples were recorded', () => {
    // The clock says when the car was moved, which was a little before the sample was taken.
    const time = [0, 0.1, 0.35, 0.45];
    const across = [1, 1, 1, 1];
    const of = (taken: number[]) =>
      find('histogram-across_0__', lapOf({ time, taken, across }, time.length));

    const holed = of([0, 0.1, 0.3625, 0.4625]);
    expect(holed.stretches).toHaveLength(2);
    expect(holed.seconds).toBeCloseTo(0.2);

    const whole = of([0.01, 0.12, 0.36, 0.46]);
    expect(whole.stretches).toHaveLength(1);
    expect(whole.seconds).toBeCloseTo(0.45);
  });

  it('share the time between samples while the clock stands still', () => {
    const time = [0, 0, 0.1, 0.1, 0.2, 0.2, 0.3, 0.3, 0.4, 0.4];
    const alternating = time.map((_, i) => i % 2);
    const samples = lapOf({ time, across: alternating });

    expect(find('histogram-across_0__1', samples).seconds).toBeCloseTo(0.2);
    expect(find('histogram-across_0_1_', samples).seconds).toBeCloseTo(0.2);
  });

  it('go as far back as the car reversed', () => {
    const place = [0.5, 0.51, 0.52, 0.51, 0.5, 0.49, 0.48, 0.49, 0.5, 0.51];
    const { stretches } = find(
      'histogram-across_0__',
      lapOf({ place, across: Array<number>(10).fill(1) }),
    );

    expect(stretches).toEqual([[0.48, 0.52]]);

    const once = lapOf({ place: [0.5, 0.52, 0.51], across: [0, 1, 0] }, 3);
    expect(find('histogram-across_0_1_', once).stretches).toEqual([[0.51, 0.52]]);
  });

  it('are not known where nothing was recorded, also when it goes on further back', () => {
    const back = lapOf(
      { time: [0, 0.1, 5, 5.1], place: [0.51, 0.52, 0.48, 0.49], across: [1, 1, 1, 1] },
      4,
    );
    expect(find('histogram-across_0__', back).stretches).toEqual([
      [0.51, 0.52],
      [0.48, 0.49],
    ]);

    const unknown = lapOf({ place: [0.1, 0.2, null, 0.4, 0.5], across: [1, 1, 1, 1, 1] }, 5);
    expect(find('histogram-across_0__', unknown).stretches).toEqual([
      [0.1, 0.2],
      [0.4, 0.5],
    ]);
  });

  it('count the first sample of the lap, when the clock stood still over the line', () => {
    const line = lapOf({ time: [0, 0, 0.1], place: [0.999, 0.001, 0.002], across: [1, 1, 0] }, 3);
    expect(find('histogram-across_0_1_', line).seconds).toBeCloseTo(0.05);
  });

  it('are never more than the bar that they are in', () => {
    const values = Array.from({ length: 400 }, (_, i) => Math.sin(i) * 10);
    const all = inOrder(Float64Array.from(values));
    const bins = binsFor({}, [all])!;
    const chosen = inOrder(Float64Array.from(values).filter((_, i) => i % 3 === 0));
    const [bars, marked] = [sharesOf(all, bins), sharesOf(chosen, bins, all.length)];

    expect(marked.every((share, i) => share <= bars[i]! + 1e-9)).toBe(true);
    expect(marked.reduce((sum, share) => sum + share, 0)).toBeCloseTo(
      (100 * chosen.length) / all.length,
    );
  });
});

describe('the values between two places on an axis', () => {
  it('are the same in both directions', () => {
    expect(endsBetween([0, 200], 0.25, 0.5)).toEqual([50, 100]);
    expect(endsBetween([0, 200], 0.5, 0.25)).toEqual([50, 100]);
  });

  it('have no end at the edge', () => {
    expect(endsBetween([0, 200], 0, 0.5)).toEqual([-Infinity, 100]);
    expect(endsBetween([0, 200], 0.5, 1)).toEqual([100, Infinity]);
  });

  it('are written as finely as the chart needs, and no finer', () => {
    expect(endsBetween([5999, 6001], 0.49, 0.51)).toEqual([5999.98, 6000.02]);
    expect(endsBetween([-2.5, 2.5], 1 / 3, 2 / 3)).toEqual([-0.833, 0.833]);
  });

  it('are whole bars, and at least one', () => {
    expect(endsBetween([0, 200], 0.31, 0.44, 10)).toEqual([60, 100]);
    expect(endsBetween([0, 200], 0.41, 0.42, 10)).toEqual([80, 100]);
    expect(endsBetween([0, 200], 0.4, 0.5, 10)).toEqual([80, 100]);
  });

  it('are the first or the last bar at the edges', () => {
    expect(endsBetween([0, 200], 0, 0, 10)).toEqual([-Infinity, 20]);
    expect(endsBetween([0, 200], 1, 1, 10)).toEqual([180, Infinity]);
  });

  it.each([
    ['5999_6001', 'Across 5999 to 6001 km/h'],
    ['12010_12013', 'Across 12010 to 12013 km/h'],
    ['100_120', 'Across 100 to 120 km/h'],
    ['12.3456_87.2222', 'Across 12.3 to 87.2 km/h'],
    ['-0.25_0.1', 'Across \u22120.25 to 0.1 km/h'],
    ['5999_', 'Across over 5999 km/h'],
    ['_33.3333333333', 'Across under 33.333 km/h'],
    ['5_5', 'Across 5 to 5 km/h'],
  ])('are written so that they can be told apart: %s', (ends, name) => {
    expect(finderOf(LAPS, readSelection(`histogram-across_0_${ends}`)!)!.name).toBe(name);
  });
});
