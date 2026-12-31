import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredRecording } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { loaderOf } from './DriverLoader';
import { createTrack } from './track';

const LAPS = driveTestLaps(Array.from({ length: 6 }, () => ({ seconds: 4 })));
const track = createTrack(2000);
const recording = (recordingId: string) =>
  ({ recordingId, endedAtUtc: '2026-08-24T19:16:30Z' }) as StoredRecording;
const [BEFORE, AFTER] = [recording('before'), recording('after')];

/** The driver left on lap 3, and came back on it. */
const DRIVER = {
  parts: [
    { recording: BEFORE, sampledLapNumbers: [1, 2, 3] },
    { recording: AFTER, sampledLapNumbers: [3, 4, 5, 6] },
  ],
  recordingOf: new Map([1, 2, 3, 4, 5, 6].map((lap) => [lap, lap < 3 ? BEFORE : AFTER])),
};

/** Answers like the read service, except for the laps that are refused, and when it is down for one. */
function serve(refused: string[] = [], down?: string) {
  const asked: string[] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const [, id, list, channels] =
      /recordings\/(\w+)\/telemetry\?lap=([\d,]+)&channels=([\w,]+)/.exec(input as string)!;
    const laps = list!.split(',').map(Number);
    const names = laps.map((lap) => `${id} ${lap}`);
    asked.push(...names);
    const status = names.some((name) => name === down)
      ? 503
      : names.some((name) => refused.includes(name))
        ? 400
        : 200;
    const answer = laps.map((lap) => ({
      ...LAPS[lap - 1]!,
      channels: Object.fromEntries(
        channels!.split(',').map((name) => [name, LAPS[lap - 1]!.channels[name]]),
      ),
    }));

    return Promise.resolve(
      new Response(
        JSON.stringify(status === 200 ? { recordingId: id, laps: answer } : { detail: 'Refused.' }),
        { status },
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

  it('are loaded with everything at once in every recording while one of them goes on', async () => {
    serve();
    const goingOn = { recordingId: 'after' } as StoredRecording;
    const parts = [DRIVER.parts[0]!, { ...DRIVER.parts[1]!, recording: goingOn }];
    const recordingOf = new Map([1, 2, 3, 4, 5, 6].map((lap) => [lap, lap < 3 ? BEFORE : goingOn]));
    const loader = loaderOf({ parts, recordingOf }, TEST_LAPS, track, 'timed')!;
    loader.want({ laps: [], others });

    await vi.waitFor(() => expect(loader.current().traces.size).toBe(6));
    const channels = vi
      .mocked(fetch)
      .mock.calls.map(([url]) => (url as string).split('channels=')[1]);
    expect(channels).toEqual([TEST_LAPS.channels.join(), TEST_LAPS.channels.join()]);
  });

  it('are tried one after the other when only the first of them is wanted', async () => {
    const asked = serve(['before 2']);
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

  it('are not asked for again after a failure, until somebody does', async () => {
    const asked = serve(['before 1', 'before 2'], 'after 5');
    const loader = load();
    loader.want({ laps: [5], firstOf: [1, 2, 4] });

    await vi.waitFor(() => expect(loader.current().refused.size).toBeGreaterThan(0));
    await new Promise((resolve) => setTimeout(resolve));
    expect(asked.filter((lap) => lap === 'after 5')).toHaveLength(1);
    expect(loader.current().failed).toBe(true);

    loader.want({ laps: [5], firstOf: [1, 2, 4] });
    expect(asked.filter((lap) => lap === 'after 5')).toHaveLength(2);
  });

  it('are none for somebody who sent nothing', () => {
    expect(loaderOf({ parts: [], recordingOf: new Map() }, TEST_LAPS, track, 'timed')).toBeNull();
  });
});
