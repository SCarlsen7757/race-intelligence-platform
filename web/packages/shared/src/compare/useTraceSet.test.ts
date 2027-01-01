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
/** One that goes on. */
const recording = { recordingId: 'r' };
const data = {
  parts: [{ recording, sampledLapNumbers: [1, 2, 3] }],
  recordingOf: new Map([1, 2, 3].map((lap) => [lap, recording])),
} as unknown as StoredSessionData;
const set: TraceSet = { id: 's', name: 'S', rows: [], reader: readerOf('extra') };

/** One more sample in each version, and the values say which one it is. */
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

  it('are shown also when more of the lap has been driven since it was loaded', async () => {
    vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
      const query = new URL(input as string, location.href).searchParams;
      const channels = query.get('channels')!.split(',');
      const laps = query
        .get('lap')!
        .split(',')
        .map((lap) => lapAt(Number(lap), channels.includes('base') ? 1 : 2, channels));
      return Promise.resolve(new Response(JSON.stringify({ recordingId: 'r', laps })));
    });
    const loader = loaderOf(data, readerOf('base'), track, 'timed');

    const { result } = renderHook(() => {
      const own = useLoader(loader, { lap: 2 });
      return useTraceSet(
        set,
        track,
        { of: data, number: 2, trace: own.traces.get(2) ?? null },
        { of: data, number: undefined, trace: null },
      );
    });

    await waitFor(() => expect(result.current.lap?.values['extra']?.[50]).toBe(2));
    expect(result.current.lap?.values['base']?.[50]).toBe(1);
    expect(result.current.problem).toBeNull();
    expect(result.current.failed).toBe(false);
  });
});
