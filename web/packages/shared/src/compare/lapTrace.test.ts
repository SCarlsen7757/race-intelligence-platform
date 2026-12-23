import { describe, expect, it } from 'vitest';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { lapEdges, lapTrace, timeLost } from './lapTrace';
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

  it('is null without positions', () => {
    const { clock, effort } = LAPS[1]!.channels;
    const lap = { ...LAPS[1]!, channels: { clock: clock!, effort: effort! } };

    expect(lapTrace(TEST_LAPS, track, lap)).toBeNull();
  });

  it('tells how much time is lost, and where', () => {
    const lost = timeLost(read(2), read(1));

    expect(lost[Math.round(0.39 * track.end)]).toBeCloseTo(0, 3);
    expect(lost[Math.round(0.45 * track.end)]).toBeCloseTo(0.15, 2);
    expect(lost[Math.round(0.51 * track.end)]).toBeCloseTo(0.3, 3);
    expect(lost.at(-1)).toBeCloseTo(0.3, 3);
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
