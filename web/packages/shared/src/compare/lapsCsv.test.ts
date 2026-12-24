import { expect, it } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { contentOfCharts, lapsCsv, type CsvContent } from './lapsCsv';
import type { Distribution, Relation, TraceReader } from './simLaps';
import { createTrack } from './track';

const reader: TraceReader = {
  channels: ['time', 'place', 'speed', 'gear'],
  read: (columns, count) => {
    const of = (name: string, scale = 1) =>
      Float64Array.from({ length: count }, (_, at) => {
        const value = columns[name]?.[at];
        return typeof value === 'number' ? value * scale : Number.NaN;
      });
    return {
      time: of('time').map((time) => Math.floor(time)),
      takenAt: of('time'),
      fraction: of('place'),
      lines: { speed: of('speed', 3.6) },
      steps: { gear: of('gear') },
      calculated: ['gear'],
    };
  },
};
const content: CsvContent = {
  columns: [
    { key: 'speed', name: 'Speed', unit: 'km/h' },
    { key: 'gear', name: 'Gear, "engaged"', unit: '' },
    { key: 'unknown', name: 'Unknown', unit: 'g' },
  ],
  readers: [reader],
};
const samples: StoredLapSamples = {
  lapNumber: 3,
  sampleCount: 4,
  channels: {
    // The first one is still from the lap before.
    time: [100, 100.02, 100.04, 100.06],
    place: [0.999, 0.001, 0.002, 0.003],
    speed: [50, 50.1, null, 0.1 + 0.2],
    gear: [4, 4, 5, null],
  },
};
const lines = (text: string) => text.split('\r\n');

it('has a line for every sample of the lap, and nothing where nothing was recorded', () => {
  const csv = lapsCsv(createTrack(2000), content, [{ sessionStart: '2026-08-24', samples }]);

  expect(lines(csv)).toEqual([
    'Session,Lap,Time (s),Place (m),Speed (km/h),"Gear, ""engaged"" (calculated)",Unknown (g)',
    '2026-08-24,3,0,2,180.36,4,',
    '2026-08-24,3,0.02,4,,5,',
    '2026-08-24,3,0.04,6,1.08,,',
    '',
  ]);
});

it('says the place in percent when nobody knows how long the track is', () => {
  const csv = lapsCsv(createTrack(undefined), content, [{ sessionStart: '', samples }]);

  expect(lines(csv)[0]).toContain('Place (%)');
  expect(lines(csv)[1]).toMatch(/^,3,0,0\.1,/);
});

it('has every series of the charts once, and says which wheel it is from', () => {
  const speed = { key: 'speed', name: 'Speed', unit: 'km/h' };
  const { columns } = contentOfCharts(
    [{ rows: [speed], reader } as unknown as Distribution],
    [
      {
        x: speed,
        y: { name: 'Slip', unit: '%' },
        plots: ['FL', 'FR'].map((name) => ({ name, x: 'speed', y: `slip${name}` })),
        reader,
      } as unknown as Relation,
    ],
  );

  expect(columns).toEqual([
    speed,
    { key: 'slipFL', name: 'Slip FL', unit: '%' },
    { key: 'slipFR', name: 'Slip FR', unit: '%' },
  ]);
});
