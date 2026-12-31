import { describe, expect, it } from 'vitest';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { lapEdges, lapTiming, lapTrace, timeLost } from './lapTrace';
import { createTrack, formatPlace, formatStretch } from './track';

const LAPS = driveTestLaps([
  { seconds: 20 },
  { seconds: 20 },
  { seconds: 20, loss: { from: 0.4, to: 0.5, seconds: 0.3 } },
  { seconds: 20 },
]);
const track = createTrack(2000);

const read = (index: number, neighbours = true) =>
  lapTrace(
    TEST_LAPS,
    track,
    LAPS[index]!,
    neighbours ? lapEdges(LAPS[index - 1]!).tail : undefined,
    neighbours ? lapEdges(LAPS[index + 1]!).head : undefined,
  )!;

describe('one lap on the grid', () => {
  it('finds both line crossings from a few samples of the laps beside it', () => {
    const lap = read(2);

    expect(lap.complete).toBe(true);
    expect(lap.elapsed.at(0)).toBe(0);
    expect(lap.elapsed.at(-1)).toBeCloseTo(20.3, 3);
  });

  it('has a value at every place, also on the line itself', () => {
    const { effort } = read(1).values;

    expect(effort).toHaveLength(track.end + 1);
    expect(effort!.some(Number.isNaN)).toBe(false);
    expect(effort![track.end / 2]).toBeCloseTo(50, 3);
  });

  it('does not make up the ends of a lap whose crossings are unknown', () => {
    const lap = read(1, false);

    expect(lap.complete).toBe(false);
    expect(lap.values.effort!.at(-1)).toBeNaN();
    expect(lap.values.effort![track.end / 2]).toBeCloseTo(50, 1);
  });

  it('has the same values to the line when it is not timed', () => {
    const timed = read(1).values.effort!;
    const { values, complete } = lapTrace(TEST_LAPS, track, LAPS[1]!, undefined, undefined, true)!;

    expect(complete).toBe(false);
    values.effort!.forEach((value, at) => expect(value).toBeCloseTo(timed[at]!, 3));
  });

  it('is not known to the line when the recording stops short of it', () => {
    const [lap] = driveTestLaps([{ seconds: 200 }]);
    const missing = Math.round((lap!.sampleCount / 200) * 0.8);
    const { values } = lapTrace(
      TEST_LAPS,
      track,
      {
        ...lap!,
        sampleCount: lap!.sampleCount - missing,
        channels: Object.fromEntries(
          Object.entries(lap!.channels).map(([name, all]) => [name, all.slice(0, -missing)]),
        ),
      },
      undefined,
      undefined,
      true,
    )!;

    expect(values.effort!.at(0)).not.toBeNaN();
    expect(values.effort![Math.floor(0.995 * track.end)]).not.toBeNaN();
    expect(values.effort!.at(-1)).toBeNaN();
  });

  it('is null without positions', () => {
    const { clock, effort } = LAPS[1]!.channels;
    const lap = { ...LAPS[1]!, channels: { clock: clock!, effort: effort! } };

    expect(lapTrace(TEST_LAPS, track, lap)).toBeNull();
  });

  it('has the same timing with fewer channels, also when only the laps beside it have positions', () => {
    const { clock, effort } = LAPS[1]!.channels;
    // The read service leaves out what has no value on the whole lap.
    const lap = { ...LAPS[1]!, channels: { clock: clock! } };
    const [before, after] = [lapEdges(LAPS[0]!).tail, lapEdges(LAPS[2]!).head];
    const trace = lapTrace(
      TEST_LAPS,
      track,
      { ...lap, channels: { clock: clock!, effort: effort! } },
      before,
      after,
    )!;

    expect(lapTiming(TEST_LAPS, track, lap, before, after)?.elapsed).toEqual(trace.elapsed);
  });

  it('tells how much time is lost, and where', () => {
    const lost = timeLost(read(2), read(1));

    expect(lost[Math.round(0.39 * track.end)]).toBeCloseTo(0, 3);
    expect(lost[Math.round(0.45 * track.end)]).toBeCloseTo(0.15, 2);
    expect(lost[Math.round(0.51 * track.end)]).toBeCloseTo(0.3, 3);
    expect(lost.at(-1)).toBeCloseTo(0.3, 3);
  });
});

describe('a lap that was only recorded from part-way round', () => {
  it('starts level where the recording starts', () => {
    const whole = LAPS[2]!;
    const skipped = Math.round(whole.sampleCount * 0.3);
    const late = lapTrace(TEST_LAPS, track, {
      ...whole,
      sampleCount: whole.sampleCount - skipped,
      channels: Object.fromEntries(
        Object.entries(whole.channels).map(([name, values]) => [name, values.slice(skipped)]),
      ),
    })!;
    const lost = timeLost(late, read(1));

    expect(lost[Math.round(0.2 * track.end)]).toBeNaN();
    expect(lost[Math.round(0.35 * track.end)]).toBeCloseTo(0, 3);
    expect(lost[Math.round(0.9 * track.end)]).toBeCloseTo(0.3, 2);
  });
});

describe('a place on the track', () => {
  it('is in metres when the length is known', () => {
    expect(formatPlace(track, track.end / 4)).toBe('500 m');
    expect(formatStretch(track, [100, 250])).toBe('200 to 500 m');
  });

  it('is in percent of the lap when it is not', () => {
    const unknown = createTrack(undefined);

    expect(formatPlace(unknown, unknown.end / 4)).toBe('25.0 %');
  });
});
