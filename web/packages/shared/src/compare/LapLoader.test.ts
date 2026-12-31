import { afterEach, describe, expect, it, vi } from 'vitest';
import type { StoredLapSamples } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { LapLoader } from './LapLoader';
import { lapEdges, lapTrace } from './lapTrace';
import { createTrack } from './track';

const slice = (lap: StoredLapSamples, from: number, to?: number): StoredLapSamples => {
  const channels = Object.fromEntries(
    Object.entries(lap.channels).map(([name, values]) => [name, values.slice(from, to)]),
  );
  return { ...lap, sampleCount: Object.values(channels)[0]!.length, channels };
};
/** The lap counter is three samples early, so the end of each lap is in the one after it. */
const LAPS = driveTestLaps(Array.from({ length: 20 }, () => ({ seconds: 4 }))).map(
  (lap, i, laps) => {
    const own = slice(lap, 0, -3);
    const early = i === 0 ? null : slice(laps[i - 1]!, -3);
    return early === null
      ? own
      : {
          ...own,
          sampleCount: own.sampleCount + 3,
          channels: Object.fromEntries(
            Object.entries(own.channels).map(([name, values]) => [
              name,
              [...early.channels[name]!, ...values],
            ]),
          ),
        };
  },
);
const track = createTrack(2000);

const { timing, channels } = TEST_LAPS;
/** What it takes to time a lap, and what is left when that is here. */
const [TIMING, REST, ALL] = [
  timing.join(),
  channels.filter((name) => !timing.includes(name)).join(),
  channels.join(),
];

/** Answers like the read service. `answer` may refuse, by status, or cut the line with null. */
function serve(
  answer: (laps: number[], channels: string) => number | null | undefined = () => undefined,
) {
  const asked: number[][] = [];
  vi.spyOn(globalThis, 'fetch').mockImplementation((input) => {
    const laps = /lap=([\d,]+)/
      .exec(input as string)![1]!
      .split(',')
      .map(Number);
    asked.push(laps);
    const names = channelsOf(input);
    const said = answer(laps, names);
    if (said === null) {
      return Promise.reject(new TypeError('network error'));
    }

    const status = said ?? 200;
    const pick = ({ channels, ...lap }: StoredLapSamples): StoredLapSamples => ({
      ...lap,
      channels: Object.fromEntries(names.split(',').map((name) => [name, channels[name]!])),
    });
    const body =
      status === 200
        ? { recordingId: 's', laps: laps.map((lap) => pick(LAPS[lap - 1]!)) }
        : { detail: `Refused ${laps.join()}.` };

    return Promise.resolve(new Response(JSON.stringify(body), { status }));
  });

  return asked;
}

/** Lap 6 is still being driven when it is timed. There is too little of it to see lap 5 cross the line. */
function growLap6() {
  const answer = vi.mocked(fetch).getMockImplementation()!;
  vi.mocked(fetch).mockImplementation(async (input, init) => {
    const response = await answer(input, init);
    if (channelsOf(input) !== TIMING) {
      return response;
    }

    const body = (await response.json()) as { laps: StoredLapSamples[] };
    const laps = body.laps.map((lap) => (lap.lapNumber === 6 ? slice(lap, 0, 2) : lap));
    return new Response(JSON.stringify({ ...body, laps }));
  });
}

const channelsOf = (input: unknown) => /channels=([\w,]+)/.exec(input as string)![1]!;
/** Which laps were asked for with these channels, request by request. */
const askedWith = (asked: number[][], channels: string) =>
  asked.filter((_, i) => channelsOf(vi.mocked(fetch).mock.calls[i]![0]) === channels);

/** Loads these laps of a session, and then all of the others. */
function load(recorded: number[], laps: number[]) {
  const loader = new LapLoader('s', recorded, TEST_LAPS, track, 'timed', true);
  loader.want({ laps, others: timing });
  return loader;
}

/** Loads the values of these laps, and no others. */
function loadUntimed(laps: number[]) {
  const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'untimed', true);
  loader.want({ laps });
  return loader;
}

/** A lap in the middle, read with all of its neighbours. */
const traceOf = (lap: number) =>
  lapTrace(
    TEST_LAPS,
    track,
    LAPS[lap - 1]!,
    lapEdges(LAPS[lap - 2]!).tail,
    lapEdges(LAPS[lap]!).head,
  )!;
const loaded = (loader: LapLoader) => [...loader.current().traces.keys()].sort((a, b) => a - b);
const upTo = (count: number) => Array.from({ length: count }, (_, i) => i + 1);

describe('loading laps', () => {
  afterEach(() => vi.restoreAllMocks());

  it('asks for the chosen laps and their neighbours first, then for the rest', async () => {
    const asked = serve();
    const loader = load(upTo(20), [12, 3]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    expect(askedWith(asked, ALL)).toEqual([
      [12, 11, 13],
      [3, 2, 4],
    ]);
    // Of the others first what it takes to time them, and nothing twice.
    const others = upTo(20).filter((lap) => ![2, 3, 4, 11, 12, 13].includes(lap));
    expect(asked.slice(2, 4)).toEqual([others.slice(0, 8), others.slice(8)]);
    expect(askedWith(asked, TIMING).flat()).toEqual(others);
    expect(askedWith(asked, REST).flat()).toEqual(others);
    expect(asked).toHaveLength(2 + 2 + 5);
  });

  it('lets what somebody waits for go before the rest', async () => {
    serve();
    const loader = load(upTo(20), [12]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    const priorities = vi.mocked(fetch).mock.calls.map(([, init]) => init!.priority);
    expect(priorities).toEqual([
      ...Array.from({ length: 4 }, () => 'auto'),
      ...Array.from({ length: 6 }, () => 'low'),
    ]);
  });

  it('can load only the first lap that has a trace, and the rest later', async () => {
    const asked = serve((laps) => (laps.includes(12) ? 400 : undefined));
    const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', true);
    loader.want({ laps: [], firstOf: [12, 5, 9] });

    await vi.waitFor(() => expect(loaded(loader)).toContain(5));
    await new Promise((resolve) => setTimeout(resolve));
    expect(new Set(asked.flat())).toEqual(new Set([12, 11, 13, 5, 4, 6]));

    loader.want({ laps: [1], others: timing });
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
    expect(asked).toEqual([[5, 6], [2], [2]]);
  });

  it('only loads what is wanted from another session', async () => {
    const asked = serve();
    const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', true);
    loader.want({ laps: [7] });

    await vi.waitFor(() => expect(loaded(loader)).toEqual([7]));
    expect(asked).toEqual([[7, 6, 8]]);
  });

  it('leaves out the laps beside it when it is not going to be timed', async () => {
    const asked = serve();
    const loader = loadUntimed([7, 9]);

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
    loader.want({ laps: [2], others: timing });
    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3]));
    expect(loader.current().failed).toBe(false);
  });

  it('reads the values of a lap the same, whatever was loaded before', async () => {
    serve();
    const alone = loadUntimed([2]);
    const after = loadUntimed([1, 3]);
    await vi.waitFor(() => expect(loaded(after)).toEqual([1, 3]));
    after.want({ laps: [2] });

    await vi.waitFor(() => expect(loaded(after)).toEqual([1, 2, 3]));
    expect(after.current().traces.get(2)).toEqual(alone.current().traces.get(2));
  });

  it('does not wait for a lap that nobody looks at any more', async () => {
    const asked = serve((laps) => (laps.includes(5) ? 503 : undefined));
    const loader = loadUntimed([5]);
    loader.want({ laps: [9] });

    await vi.waitFor(() => expect(loaded(loader)).toEqual([9]));
    expect(loader.current().failed).toBe(false);

    loader.want({ laps: [10] });
    loader.want({ laps: [10, 11] });
    await vi.waitFor(() => expect(loaded(loader)).toEqual([9, 10, 11]));
    expect(asked).toEqual([[5], [9], [10], [11]]);
  });

  it('can be stopped and started again', async () => {
    serve();
    const loader = load(upTo(3), [2]);
    loader.stop();
    loader.want({ laps: [2], others: timing });

    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3]));
  });

  it('has the timing of every lap before the values of those that nobody chose', async () => {
    serve((laps, names) => (names !== TIMING && !laps.includes(12) ? 503 : undefined));
    const loader = load(upTo(20), [12]);

    await vi.waitFor(() => expect(loader.current().timings.size).toBe(20));
    await new Promise((resolve) => setTimeout(resolve));
    expect(loaded(loader)).toEqual([12]);
    // Nobody misses what is loaded ahead.
    expect(loader.current().failed).toBe(false);
    const { elapsed, started, complete } = traceOf(5);
    expect(loader.current().timings.get(5)).toEqual({ elapsed, started, complete });
  });

  it('has every value of a lap that was only timed before, also at the line', async () => {
    let isDown = true;
    serve((laps, names) => (names !== TIMING && !laps.includes(12) && isDown ? 503 : undefined));
    const loader = load(upTo(20), [12]);
    await vi.waitFor(() => expect(loader.current().timings.size).toBe(20));
    await new Promise((resolve) => setTimeout(resolve));
    const timed = loader.current().timings.get(5);

    isDown = false;
    loader.want({ laps: [5] });
    await vi.waitFor(() => expect(loaded(loader)).toEqual([5, 12]));
    expect(loader.current().traces.get(5)).toEqual(traceOf(5));
    // What is drawn with it is not drawn again.
    expect(loader.current().timings.get(5)).toBe(timed);
  });

  it.each([
    ['', false],
    [', also when the rest of the others does not come', true],
  ])('times a lap that has grown again, and those beside it%s', async (_, isBroken) => {
    const asked = serve((laps, names) =>
      names !== TIMING && laps.includes(7) && isBroken ? 503 : undefined,
    );
    growLap6();
    const loader = load(upTo(9), [2]);

    await vi.waitFor(() => expect(askedWith(asked, ALL)).toContainEqual([6]));
    await new Promise((resolve) => setTimeout(resolve, 20));
    expect(askedWith(asked, ALL)).toEqual([[2, 1, 3], [6], ...(isBroken ? [[7, 8, 9]] : [])]);
    const { timings, traces, failed } = loader.current();
    expect(failed).toBe(false);
    expect(traces.has(7)).toBe(!isBroken);
    for (const lap of [5, 6, 7]) {
      const { elapsed, started, complete } = traceOf(lap);
      expect(timings.get(lap)).toMatchObject({ elapsed, started, complete });
    }
  });

  it('has no old times of a lap that has grown, also when it can not be loaded again', async () => {
    let isDown = true;
    const asked = serve((laps, names) =>
      names === ALL && laps[0] === 6 && isDown ? 503 : undefined,
    );
    growLap6();
    const loader = load(upTo(9), [2]);
    /** What there was of these three each time that the page heard of it, without what stayed the same. */
    const seen: string[] = [];
    loader.subscribe(() => {
      const { timings, failed } = loader.current();
      const timed = [5, 6, 7].filter((lap) => timings.has(lap)).join();
      const now = `${timed}${failed ? ' failed' : ''}`;
      if (seen.at(-1) !== now) {
        seen.push(now);
      }
    });

    await vi.waitFor(() => expect(loader.current().failed).toBe(true));
    // They go when it is found, and not when the answer comes.
    expect(seen).toEqual(['', '5,6,7', '', ' failed']);
    expect([...loader.current().timings.keys()].sort()).toEqual([1, 2, 3, 4, 8, 9]);
    expect(loaded(loader).filter((lap) => lap >= 5 && lap <= 7)).toEqual([]);

    isDown = false;
    loader.want({ laps: [2], others: timing });
    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(9)));
    expect(loader.current().failed).toBe(false);
    expect(askedWith(asked, ALL)).toEqual([[2, 1, 3], [6], [6]]);
    expect(askedWith(asked, TIMING).flat()).toEqual([4, 5, 6, 7, 8, 9]);
    for (const lap of [5, 6, 7]) {
      expect(loader.current().traces.get(lap)).toEqual(traceOf(lap));
      const { elapsed, started, complete } = traceOf(lap);
      expect(loader.current().timings.get(lap)).toMatchObject({ elapsed, started, complete });
    }
  });

  it('has no times of a lap that is refused when it was found to have grown', async () => {
    // It is found when it comes together with others, and has grown too long when it is asked for alone.
    serve((laps, names) =>
      names !== TIMING && laps.includes(6) && laps.length === 1 ? 400 : undefined,
    );
    growLap6();
    const loader = load(upTo(9), [2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual([1, 2, 3, 4, 5, 7, 8, 9]));
    const { timings, refused, failed } = loader.current();
    expect([...refused]).toEqual([[6, 'Refused 6.']]);
    expect(failed).toBe(false);
    expect(timings.has(6)).toBe(false);
    expect(timings.get(5)!.complete).toBe(false);
    for (const [lap, alone] of [
      [5, lapTrace(TEST_LAPS, track, LAPS[4]!, lapEdges(LAPS[3]!).tail)!],
      [7, lapTrace(TEST_LAPS, track, LAPS[6]!, undefined, lapEdges(LAPS[7]!).head)!],
    ] as const) {
      const { elapsed, started, complete } = alone;
      expect(timings.get(lap)).toMatchObject({ elapsed, started, complete });
    }
  });

  it.each([
    // Those that come with it are loaded alone first when it is refused, and nobody knows which is to blame.
    // The same when the line is cut, which is the null.
    ['its timing', 400, TIMING, [[6]]],
    ['its timing', null, TIMING, [[6]]],
    [
      'its timing',
      503,
      TIMING,
      [
        [4, 5, 6],
        [7, 8, 9],
      ],
    ],
    ['the rest of its channels', 400, REST, [[6]]],
    ['the rest of its channels', null, REST, [[6]]],
    ['the rest of its channels', 503, REST, [[4, 5, 6]]],
  ])('asks for all of a lap at once when %s answers %d', async (_, status, part, atOnce) => {
    const asked = serve((laps, names) => (names === part && laps.includes(6) ? status : undefined));
    const loader = load(upTo(9), [2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(9)));
    expect(loader.current().refused.size).toBe(0);
    expect(askedWith(asked, ALL)).toEqual([[2, 1, 3], ...atOnce]);
    for (const lap of [5, 6, 7]) {
      expect(loader.current().traces.get(lap)).toEqual(traceOf(lap));
    }
  });

  it('asks for one lap at a time when several take too long', async () => {
    serve((laps) => (laps.length > 1 ? 408 : undefined));
    const loader = load(upTo(9), [2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(9)));
    expect(loader.current().failed).toBe(false);
  });

  it.each([400, 408, 503])('keeps the times of a lap when its values answer %d', async (status) => {
    const asked = serve((laps, names) =>
      names !== TIMING && laps.includes(6) ? status : undefined,
    );
    const loader = load(upTo(9), [2]);

    // Those that come after it are only asked for when it was refused.
    await vi.waitFor(() =>
      status !== 503
        ? expect(loaded(loader)).toEqual([1, 2, 3, 4, 5, 7, 8, 9])
        : expect(askedWith(asked, REST).flat()).toContain(6),
    );
    await new Promise((resolve) => setTimeout(resolve, 20));
    const { timings, refused, failed } = loader.current();
    expect(failed).toBe(false);
    expect([...refused.keys()]).toEqual(status !== 503 ? [6] : []);
    for (const lap of upTo(8).slice(1)) {
      const { elapsed, started, complete } = traceOf(lap);
      expect(timings.get(lap)).toMatchObject({ elapsed, started, complete });
    }
  });

  it('asks for everything at once while the recording goes on, and for all that is missing after a failure', async () => {
    let isDown = false;
    const asked = serve((laps) => (isDown && laps.includes(9) ? null : undefined));
    const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', false);
    let busiest = 0;
    let isTimedOnly = false;
    loader.subscribe(() => {
      const { traces, timings } = loader.current();
      isTimedOnly ||= [...timings.keys()].some((lap) => !traces.has(lap));
    });
    const answer = vi.mocked(fetch).getMockImplementation()!;
    let busy = 0;
    vi.mocked(fetch).mockImplementation(async (...request) => {
      busiest = Math.max(busiest, ++busy);
      await new Promise((resolve) => setTimeout(resolve));
      return answer(...request).finally(() => busy--);
    });

    isDown = true;
    loader.want({ laps: [20, 2], others: timing });
    await vi.waitFor(() => expect(loader.current().failed).toBe(true));
    expect(asked).toEqual([
      [20, 2, 19, 1, 3],
      [4, 5, 6, 7, 8, 9, 10, 11],
    ]);

    isDown = false;
    loader.want({ laps: [20, 2], others: timing });
    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    expect(asked.slice(2)).toEqual([
      [4, 5, 6, 7, 8, 9, 10, 11],
      [12, 13, 14, 15, 16, 17, 18],
    ]);
    expect(askedWith(asked, ALL)).toEqual(asked);
    // Another lap that is chosen waits for its turn, and does not stop what is on its way.
    const other = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', false);
    const before = asked.length;
    other.want({ laps: [4, 2], firstOf: [13], others: timing });
    const sent = vi.mocked(fetch).mock.calls.length;
    // Right after the second request went out.
    await new Promise<void>((resolve) => {
      const stop = other.subscribe(() => {
        queueMicrotask(() => {
          expect(vi.mocked(fetch).mock.calls).toHaveLength(sent + 1);
          resolve();
        });
        stop();
      });
    });
    other.want({ laps: [20, 2], firstOf: [13], others: timing });
    await vi.waitFor(() => expect(loaded(other)).toEqual(upTo(20)));
    expect(asked.slice(before)).toEqual([
      [4, 2, 3, 5, 1],
      [6, 7, 8, 9, 10, 11, 12, 13],
      [20, 19],
      [14, 15, 16, 17, 18],
    ]);
    // Only the fastest lap is wanted, whichever two are chosen.
    const corners = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', false);
    const then = asked.length;
    corners.want({ laps: [4, 2], firstOf: [13] });
    await vi.waitFor(() => expect(loaded(corners)).toEqual([13]));
    expect(asked.slice(then)).toEqual([[13, 12, 14]]);
    expect(busiest).toBe(1);
    expect(isTimedOnly).toBe(false);
  });

  it('does not mind that a lap failed which nobody wants any more', async () => {
    serve();
    const loader = new LapLoader('s', upTo(20), TEST_LAPS, track, 'timed', true);
    loader.want({ laps: [2] });
    await vi.waitFor(() => expect(loaded(loader)).toContain(2));

    let fail = () => {};
    vi.mocked(fetch).mockImplementation(
      () =>
        new Promise((resolve) => {
          fail = () => resolve(new Response('{}', { status: 503 }));
        }),
    );
    loader.want({ laps: [6] });
    loader.want({ laps: [2] });
    fail();
    await new Promise((resolve) => setTimeout(resolve));
    expect(loader.current().failed).toBe(false);
  });

  it('leaves what is loaded ahead for a lap that is chosen', async () => {
    const asked = serve();
    const answer = vi.mocked(fetch).getMockImplementation()!;
    let ahead: AbortSignal | null | undefined;
    vi.mocked(fetch).mockImplementation((input, init) => {
      if (init!.priority === 'low' && ahead === undefined) {
        ahead = init!.signal;
        void answer(input, init);
        return new Promise(() => {});
      }

      return answer(input, init);
    });
    const loader = load(upTo(20), [12]);
    await vi.waitFor(() => expect(ahead).toBeDefined());
    expect(asked.at(-1)).toEqual([1, 2, 3]);

    // One that is here already has nothing to wait for.
    loader.want({ laps: [12], others: timing });
    expect(ahead!.aborted).toBe(false);
    loader.want({ laps: [18], others: timing });
    expect(ahead!.aborted).toBe(true);
    expect(asked.at(-1)).toEqual([18, 17, 19]);
    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
  });

  it('asks for one lap at a time after the line was cut, and then for more again', async () => {
    let cuts = 2;
    const asked = serve(() => (cuts-- > 0 ? null : undefined));
    const loader = load(upTo(20), [12, 3]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(20)));
    expect(loader.current().failed).toBe(false);
    expect(asked.slice(0, 5)).toEqual([[12, 11, 13], [3, 2, 4], [12], [11, 13], [3, 2, 4]]);
  });

  it('goes on with one lap at a time when the line is too slow for more', async () => {
    let requests = 0;
    serve(() => undefined);
    const answer = vi.mocked(fetch).getMockImplementation()!;
    vi.mocked(fetch).mockImplementation((input, init) =>
      requests++ < 2
        ? Promise.reject(new DOMException('Too long.', 'TimeoutError'))
        : answer(input, init),
    );
    const loader = load(upTo(9), [5, 2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(upTo(9)));
    expect(loader.current().failed).toBe(false);
  });

  it.each([
    ['once', 1, [1, 2, 3, 4], []],
    ['always', 99, [1, 2, 4], [3]],
  ])('has the others when one lap takes too long %s', async (_, times, there, refused) => {
    let left = times;
    serve((laps, names) =>
      names === ALL && laps.includes(3) && (laps.length > 1 || left-- > 0) ? 408 : undefined,
    );
    const loader = load(upTo(4), [2]);

    await vi.waitFor(() => expect(loaded(loader)).toEqual(there));
    expect([...loader.current().refused.keys()]).toEqual(refused);
    expect(loader.current().failed).toBe(false);
  });

  it('gives up when a single lap does not come through either', async () => {
    const asked = serve(() => null);
    const loader = load(upTo(3), [2]);

    await vi.waitFor(() => expect(loader.current().failed).toBe(true));
    expect(asked).toEqual([[2, 1, 3], [2]]);
  });
});
