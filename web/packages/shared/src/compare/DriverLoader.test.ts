import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredRecording } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { loaderOf } from './DriverLoader';
import { createTrack } from './track';

const LAPS = driveTestLaps(Array.from({ length: 6 }, () => ({ seconds: 4 })));
const track = createTrack(2000);
const recording = (recordingId: string) => ({ recordingId }) as StoredRecording;
const [BEFORE, AFTER] = [recording('before'), recording('after')];

/** The driver left on lap 3, and came back on it. */
const DRIVER = {
  parts: [
    { recording: BEFORE, sampledLapNumbers: [1, 2, 3] },
    { recording: AFTER, sampledLapNumbers: [3, 4, 5, 6] },
  ],
  recordingOf: new Map([1, 2, 3, 4, 5, 6].map((lap) => [lap, lap < 3 ? BEFORE : AFTER])),
};

/** Answers like the read service, except for the laps that are refused. */
function serve(...refused: string[]) {
  const asked: string[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const [, id, list] = /recordings\/(\w+)\/telemetry\?lap=([\d,]+)/.exec(input as string)!;
    const laps = list!.split(',').map(Number);
    const names = laps.map((lap) => `${id} ${lap}`);
    asked.push(...names);
    const isRefused = names.some((name) => refused.includes(name));

    return Promise.resolve(
      new Response(
        JSON.stringify(
          isRefused
            ? { detail: 'Refused.' }
            : { recordingId: id, laps: laps.map((lap) => LAPS[lap - 1]) },
        ),
        { status: isRefused ? 400 : 200 },
      ),
    );
  });

  return asked;
}

const load = () => loaderOf(DRIVER, TEST_LAPS, track, 'timed')!;
const others = TEST_LAPS.timing;

describe('the laps of a driver who came back', () => {
  afterEach(() => vi.restoreAllMocks());

  it('are all there, and only timed with what the same recording has', async () => {
    serve();
    const loader = load();
    loader.want({ laps: [2], others });

    await vi.waitFor(() => expect(loader.current().traces.size).toBe(6));
    const complete = [...loader.current().traces].filter(([, trace]) => trace!.complete);
    // The end of lap 2 is in the first recording, and the beginning of lap 3 is not in the second.
    expect(complete.map(([lap]) => lap).sort()).toEqual([2, 4, 5]);
  });

  it('are asked of the recording that has them', async () => {
    const asked = serve();
    const loader = load();
    loader.want({ laps: [2, 5] });

    await vi.waitFor(() =>
      expect([...loader.current().traces.keys()]).toEqual(expect.arrayContaining([2, 5])),
    );
    expect(asked.toSorted()).toEqual([
      'after 4',
      'after 5',
      'after 6',
      'before 1',
      'before 2',
      'before 3',
    ]);
  });

  it('are tried one after the other when only the first of them is wanted', async () => {
    const asked = serve('before 2');
    const loader = load();
    loader.want({ laps: [], firstOf: [2, 5, 1] });

    await vi.waitFor(() => expect(loader.current().traces.has(5)).toBe(true));
    await new Promise((resolve) => setTimeout(resolve));
    expect(new Set(asked)).toEqual(
      new Set(['before 1', 'before 2', 'before 3', 'after 4', 'after 5', 'after 6']),
    );
    expect(asked).not.toContain('after 3');

    loader.want({ laps: [1], others });
    await vi.waitFor(() => expect(loader.current().traces.size).toBe(5));
    expect([...loader.current().refused.keys()]).toEqual([2]);
  });

  it('are none for somebody who sent nothing', () => {
    expect(loaderOf({ parts: [], recordingOf: new Map() }, TEST_LAPS, track, 'timed')).toBeNull();
  });
});
