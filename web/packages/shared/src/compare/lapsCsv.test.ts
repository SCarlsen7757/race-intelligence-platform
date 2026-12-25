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
      recorded: { time: of('time'), gear: of('gear') },
      fraction: of('place'),
      lines: { speed: of('speed', 3.6) },
      // Without reverse, like on the screen.
      steps: { gear: of('gear').map((gear) => Math.max(1, gear)) },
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
    gear: [4, 4, -1, null],
  },
};
const lines = (text: string) => text.split('\r\n');

it('has a line for every sample of the lap, and nothing where nothing was recorded', () => {
  const csv = lapsCsv(createTrack(2000), content, [
    { sessionStart: '2026-08-24', driver: 'Bo', simDriverId: 'id-1', samples },
  ]);

  expect(lines(csv)).toEqual([
    'Session,Driver,Driver ID,Lap,Time (s),Place (m),Speed (km/h),"Gear, ""engaged"" (calculated)",Unknown (g)',
    '2026-08-24,Bo,id-1,3,0,2,180.36,4,',
    '2026-08-24,Bo,id-1,3,0.02,4,,-1,',
    '2026-08-24,Bo,id-1,3,0.04,6,1.08,,',
    '',
  ]);
});

it('keeps samples from places that are not known', () => {
  const place = [null, 0.1, null, 0.3];
  const csv = lapsCsv(createTrack(2000), content, [
    {
      sessionStart: '',
      driver: '',
      simDriverId: '',
      samples: { ...samples, channels: { ...samples.channels, place } },
    },
  ]);

  expect(
    lines(csv)
      .slice(1, -1)
      .map((line) => line.split(',').slice(4, 7)),
  ).toEqual([
    ['0', '', '180'],
    ['0.02', '200', '180.36'],
    ['0.04', '', ''],
    ['0.06', '600', '1.08'],
  ]);
});

it('leaves out a sample from an unknown place on the lap before', () => {
  const place = [null, 0.999, 0.001, 0.002];
  const csv = lapsCsv(createTrack(2000), content, [
    {
      sessionStart: '',
      driver: '',
      simDriverId: '',
      samples: { ...samples, channels: { ...samples.channels, place } },
    },
  ]);

  expect(lines(csv).slice(1)).toEqual([',,,3,0,2,,-1,', ',,,3,0.02,4,1.08,,', '']);
});

it('says the place in percent when nobody knows how long the track is', () => {
  const csv = lapsCsv(createTrack(undefined), content, [
    { sessionStart: '', driver: '', simDriverId: '', samples },
  ]);

  expect(lines(csv)[0]).toContain('Place (%)');
  expect(lines(csv)[1]).toMatch(/^,,,3,0,0\.1,/);
});

it.each([
  ['Bo, "the fast"', '"Bo, ""the fast"""'],
  ['=1+1', "'=1+1"],
  ['@Bo,', `"'@Bo,"`],
])('writes the name %s so that it is only a name', (driver, cell) => {
  const csv = lapsCsv(createTrack(2000), content, [
    { sessionStart: '', driver, simDriverId: '', samples },
  ]);

  expect(lines(csv)[1]!.startsWith(`,${cell},,3,`)).toBe(true);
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
