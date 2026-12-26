import { expect, it } from 'vitest';
import type { LapLine } from './drawLapLines';
import { lapLinesInWords } from './lapLinesInWords';

const line = (name: string, values: readonly number[], more: Partial<LapLine> = {}): LapLine => ({
  name,
  chosen: false,
  points: values.map((value, lap) => ({ lap, value })),
  stops: [],
  out: false,
  ...more,
});

it('says where each line begins and ends, and leaves out the crowd', () => {
  const chart = {
    laps: [0, 2],
    range: [1, 9],
    levels: [],
    label: (value: number) => `P${value}`,
  } as const;
  const lines = [
    line('ASH', [4, 3, 1], { chosen: true }),
    line('BLU', [2, 5, 5], { near: true }),
    line('COL', [9]),
    line('DEE', [0, 0, 0]),
    line('ELM', []),
  ];

  expect(lapLinesInWords({ ...chart, lines, crowd: true })).toBe(
    'ASH: P4 at the start, P1 on lap 2. BLU: P2 at the start, P5 on lap 2.',
  );
  // All of them, but not the one that the others are measured from, nor one without a lap.
  expect(lapLinesInWords({ ...chart, lines: lines.slice(2), words: (v) => `${v} s behind` })).toBe(
    'COL: 9 s behind at the start.',
  );
});
