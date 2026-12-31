import { renderHook, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { loaderOf } from './DriverLoader';
import type { TraceReader, TraceSet } from './simLaps';
import type { StoredSessionData } from './storedSession';
import { createTrack } from './track';
import { useLoader } from './useLapTraces';
import { useTraceSet } from './useTraceSet';

/** Reads one value, that is the same all the way round. */
const readerOf = (name: string): TraceReader => ({
  channels: ['time', 'place', name],
  read: (columns) => ({
    time: columns['time'] as number[],
    fraction: columns['place'] as number[],
    lines: { [name]: columns[name] as number[] },
    steps: {},
  }),
});

const track = createTrack(200);
const recording = { recordingId: 'r' };
const data = {
  parts: [{ recording, sampledLapNumbers: [1, 2, 3] }],
  recordingOf: new Map([1, 2, 3].map((lap) => [lap, recording])),
} as unknown as StoredSessionData;
const set: TraceSet = { id: 's', name: 'S', rows: [], reader: readerOf('extra') };

/** One more sample each time, and the values say which time it was. */
const lapAt = (lapNumber: number, version: number, channels: string[]): StoredLapSamples => {
  const sampleCount = 100 + version;
  const at = Array.from({ length: sampleCount }, (_, i) => i / sampleCount);
  const values: Record<string, number[]> = {
    time: at.map((place) => (lapNumber + place) * 10),
    place: at,
  };
  return {
    lapNumber,
    sampleCount,
    channels: Object.fromEntries(
      channels.map((name) => [name, values[name] ?? at.map(() => version)]),
    ),
  };
};

describe('the values of another set of traces', () => {
  afterEach(() => vi.restoreAllMocks());

  it.each([
    ['newer than the lap', { base: [1, 3], extra: [2, 3] }],
    ['older than the lap', { base: [2, 3], extra: [1, 3] }],
    ['newer time after time', { base: [1, 3, 5], extra: [2, 4, 5] }],
    ['of the same samples', { base: [1], extra: [1] }],
  ])('are never put together with other samples when they are %s', async (_, versions) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const query = new URL(input as string, location.href).searchParams;
      const channels = query.get('channels')!.split(',');
      const laps = query.get('lap')!.split(',').map(Number);
      const left = channels.includes('base') ? versions.base : versions.extra;
      const version = laps.includes(2) && left.length > 1 ? left.shift()! : left[0]!;
      const body = { laps: laps.map((lap) => lapAt(lap, version, channels)) };
      return new Response(JSON.stringify({ recordingId: 'r', ...body }));
    });
    const last = versions.base.at(-1)!;
    const base = loaderOf(data, readerOf('base'), track, 'timed');
    const drawn: (readonly [number | undefined, number | undefined])[] = [];

    renderHook(() => {
      const own = useLoader(base, { lap: 2 });
      const { lap } = useTraceSet(
        set,
        track,
        { of: data, number: 2, trace: own.traces.get(2) ?? null, renew: own.renew },
        { of: data, number: undefined, trace: null, renew: own.renew },
      );
      drawn.push([lap?.values['base']?.[50], lap?.values['extra']?.[50]]);
    });

    await waitFor(() => expect(drawn.at(-1)).toEqual([last, last]));
    const together = drawn.filter(([own, extra]) => own !== undefined && extra !== undefined);
    expect(together.filter(([own, extra]) => own !== extra)).toEqual([]);
    // And then it is left alone.
    const requests = vi.mocked(fetch).mock.calls.length;
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(vi.mocked(fetch).mock.calls).toHaveLength(requests);
  });
});
