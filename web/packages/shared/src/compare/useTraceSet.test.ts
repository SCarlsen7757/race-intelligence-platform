import { renderHook, waitFor } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { loaderOf } from './DriverLoader';
import type { TraceReader, TraceSet } from './simLaps';
import type { StoredSessionData } from './storedSession';
import { reloadPage } from './reloadPage';
import { createTrack } from './track';
import { useLoader } from './useLapTraces';
import { useTraceSet } from './useTraceSet';

vi.mock('./reloadPage');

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

  it.each([
    ['newer than the lap', 1, 2],
    ['older than the lap', 2, 1],
    ['of the same samples', 1, 1],
  ])('are only put together with the same samples, when they are %s', async (_, base, extra) => {
    vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
      const query = new URL(input as string, location.href).searchParams;
      const channels = query.get('channels')!.split(',');
      const version = channels.includes('base') ? base : extra;
      const laps = query
        .get('lap')!
        .split(',')
        .map((lap) => lapAt(Number(lap), version, channels));
      return Promise.resolve(new Response(JSON.stringify({ recordingId: 'r', laps })));
    });
    const loader = loaderOf(data, readerOf('base'), track, 'timed');
    const drawn: (readonly [number | undefined, number | undefined])[] = [];

    const { result } = renderHook(() => {
      const own = useLoader(loader, { lap: 2 });
      const shown = useTraceSet(
        set,
        track,
        { of: data, number: 2, trace: own.traces.get(2) ?? null },
        { of: data, number: undefined, trace: null },
      );
      drawn.push([shown.lap?.values['base']?.[50], shown.lap?.values['extra']?.[50]]);
      return shown;
    });

    if (base === extra) {
      await waitFor(() => expect(drawn.at(-1)).toEqual([base, extra]));
      expect(result.current.problem).toBeNull();
      return;
    }

    await waitFor(() => expect(result.current.problem).toMatch(/^More of this lap/));
    expect(drawn.at(-1)).toEqual([base, undefined]);
    expect(drawn.filter(([, extra]) => extra !== undefined)).toEqual([]);
    expect(result.current.failed).toBe(true);
    result.current.retry();
    expect(reloadPage).toHaveBeenCalledOnce();
  });
});
