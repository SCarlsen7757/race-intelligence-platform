import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { LapLoader, type Extent } from './LapLoader';
import { createTrack } from './track';

const LAPS = driveTestLaps(Array.from({ length: 20 }, () => ({ seconds: 4 })));
const track = createTrack(2000);

/** Answers like the read service. `answer` may refuse, by status. */
function serve(answer: (laps: number[]) => number | undefined = () => undefined) {
  const asked: number[][] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const laps = /lap=([\d,]+)/
      .exec(input as string)![1]!
      .split(',')
      .map(Number);
    asked.push(laps);
    const status = answer(laps) ?? 200;
    const body =
      status === 200
        ? { recordingId: 's', laps: laps.map((lap): StoredLapSamples => LAPS[lap - 1]!) }
        : { detail: `Refused ${laps.join()}.` };

    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  });

  return asked;
}

function load(recorded: number[], wanted: number[], extent: Extent = 'every') {
  const loader = new LapLoader('s', recorded, TEST_LAPS, track, extent);
  loader.want(wanted);
  return loader;
}

const loaded = (loader: LapLoader) => [...loader.current().traces.keys()].sort((a, b) => a - b);
const upTo = (count: number) => Array.from({ length: count }, (_, i) => i + 1);

describe('loading laps', () => {
  afterEach(() => vi.restoreAllMocks());

  it('asks for the chosen laps and their neighbours first, then for the rest', async () => {
    const asked = serve();
    const loader = load(upTo(20), [12, 3]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    expect(asked[0]).toEqual([12, 3, 11, 13, 2, 4]);
    expect(asked.flat().sort((a, b) => a - b)).toEqual(upTo(20));
    expect(Math.max(...asked.map((laps) => laps.length))).toBe(8);
  });

  it('lets what somebody waits for go before the rest', async () => {
    serve();
    const loader = load(upTo(20), [12]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    const priorities = vi.mocked(fetch).mock.calls.map(([, init]) => init!.priority);
    expect(priorities).toEqual(['auto', 'low', 'low', 'low']);
  });

  it('can load only the first lap that has a trace, and the rest later', async () => {
    const asked = serve((laps) => (laps.includes(12) ? 400 : undefined));
    const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'every');
    loader.wantFirstOf([12, 5, 9]);

    await vi.waitFor(() => expect(loaded(loader)).toContain(5));
    await new Promise((resolve) => setTimeout(resolve));
    expect(new Set(asked.flat())).toEqual(new Set([12, 11, 13, 5, 4, 6]));

    loader.want([1]);
    await vi.waitFor(() => expect(loaded(loader)).toHaveLength(19));
    expect(asked.flat().filter((lap) => lap === 5)).toHaveLength(1);
  });

  it('knows both crossings of a lap, also when its neighbour came in another request', async () => {
    serve();
    const loader = load(upTo(20), [1]);

    await vi.waitFor(() => expect(loaded(loader)).toHaveLength(20));
    const complete = [...loader.current().traces].filter(([, trace]) => trace!.complete);
    expect(complete.map(([lap]) => lap).sort((a, b) => a - b)).toEqual(upTo(20).slice(1, -1));
  });

  it('never asks for a lap that was not recorded', async () => {
    const asked = serve();
    const loader = load([2, 5, 6], [5]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual([2, 5, 6]));
    expect(asked).toEqual([[5, 6], [2]]);
  });

  it('only loads what is wanted from another session', async () => {
    const asked = serve();
    const loader = load(upTo(20), [7], 'wanted');

    await vi.waitFor(() => expect(loaded(loader)).toEqual([7]));
    expect(asked).toEqual([[7, 6, 8]]);
  });

  it('leaves out the laps beside it when it is not going to be timed', async () => {
    const asked = serve();
    const loader = load(upTo(20), [7, 9], 'untimed');

    await vi.waitFor(() => expect(loaded(loader)).toEqual([7, 9]));
    expect(asked).toEqual([[7, 9]]);
    expect(loader.current().traces.get(7)!.values.effort!.some(Number.isNaN)).toBe(false);
  });

  it('lets one refused lap spoil nothing but itself', async () => {
    serve((laps) => (laps.includes(4) ? 400 : undefined));
    const loader = load(upTo(6), [3]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3, 5, 6]));
    expect([...loader.current().refused]).toEqual([[4, 'Refused 4.']]);
    expect(loader.current().failed).toBe(false);
  });

  it('stops when the service is down, and goes on when asked again', async () => {
    let down = true;
    const asked = serve(() => (down ? 503 : undefined));
    const loader = load(upTo(3), [2]);

    await vi.waitFor(() => expect(loader.current().failed).toBe(true));
    expect(asked).toHaveLength(1);

    down = false;
    loader.want([2]);
    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3]));
    expect(loader.current().failed).toBe(false);
  });

  it('reads the values of a lap the same, whatever was loaded before', async () => {
    serve();
    const alone = load(upTo(20), [2], 'untimed');
    const after = load(upTo(20), [1, 3], 'untimed');
    await vi.waitFor(() => expect(loaded(after)).toEqual([1, 3]));
    after.want([2]);

    await vi.waitFor(() => expect(loaded(after)).toEqual([1, 2, 3]));
    expect(after.current().traces.get(2)).toEqual(alone.current().traces.get(2));
  });

  it('does not wait for a lap that nobody looks at any more', async () => {
    const asked = serve((laps) => (laps.includes(5) ? 503 : undefined));
    const loader = load(upTo(20), [5], 'untimed');
    loader.want([9]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual([9]));
    expect(loader.current().failed).toBe(false);

    loader.want([10]);
    loader.want([10, 11]);
    await vi.waitFor(() => expect(loaded(loader)).toEqual([9, 10, 11]));
    expect(asked).toEqual([[5], [9], [10], [11]]);
  });

  it('can be stopped and started again', async () => {
    serve();
    const loader = load(upTo(3), [2]);
    loader.stop();
    loader.want([2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3]));
  });
});
