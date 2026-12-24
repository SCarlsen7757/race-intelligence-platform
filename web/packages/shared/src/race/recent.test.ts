import { describe, expect, it } from 'vitest';
import { lapTrace } from '../compare/lapTrace';
import type { LapTrace, RecordedLap, RecordedLaps } from '../compare/simLaps';
import { createTrack } from '../compare/track';
import type { StoredLapSamples } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { recent, type Recent } from './recent';

const track = createTrack(2000);
const traceOf = ({ lap, before, after }: RecordedLap): LapTrace | null =>
  lapTrace(TEST_LAPS, track, lap, before, after);

/** Lap 1 has 0 to 100 round the lap, lap 2 has 1000 more, and so on. */
const laps = driveTestLaps([{ seconds: 20 }, { seconds: 30 }, { seconds: 25 }]).map((lap) => ({
  ...lap,
  channels: {
    ...lap.channels,
    effort: lap.channels.effort!.map((value) => Number(value) + 1000 * lap.lapNumber),
  },
}));
const whole = (lap: StoredLapSamples): RecordedLap => ({
  lap,
  before: undefined,
  after: undefined,
});

/** What there is when this share of the last of these laps has been driven. */
function at(share: number, driven: readonly StoredLapSamples[] = laps): Recent {
  const last = driven.at(-1)!;
  const sampleCount = Math.round(last.sampleCount * share);
  const recorded: RecordedLaps = {
    version: 1,
    running: whole({ ...last, sampleCount }),
    completed: driven.slice(0, -1).reverse().slice(0, 2).map(whole),
    best: null,
  };

  return recent(TEST_LAPS, track, recorded, traceOf)!;
}

describe('the last seconds', () => {
  it('end now and go ten seconds back', () => {
    const { time } = at(0.6);
    expect(time.at(-1)).toBe(0);
    expect(time[0]).toBeLessThanOrEqual(-10);
    expect(time[0]).toBeGreaterThan(-10.5);
    expect(time).toEqual(time.toSorted((a, b) => a - b));
  });

  it('are compared with the same places on the lap before, whatever the pace', () => {
    const { values, reference } = at(0.6);
    values.effort!.forEach((value, i) => expect(reference.effort![i]).toBeCloseTo(value - 1000, 1));
  });

  it('are compared with the lap before that one, for what was driven before the line', () => {
    const { time, values, reference } = at(0.2);
    // Lap 3 began five seconds ago.
    const lap = (moment: number) => {
      const i = time.findIndex((each) => each >= moment);
      return [values.effort![i]!, reference.effort![i]!].map((value) => Math.floor(value / 1000));
    };
    expect(lap(-7)).toEqual([2, 1]);
    expect(lap(-3)).toEqual([3, 2]);
  });

  it('have nothing to be compared with on the first lap', () => {
    const { values, reference } = at(0.6, laps.slice(0, 1));
    expect(values.effort!.every(Number.isFinite)).toBe(true);
    expect(reference.effort!.every(Number.isNaN)).toBe(true);
  });

  it('do not join what is on each side of a hole', () => {
    const lap = laps[2]!;
    const kept = (_: unknown, i: number) => i < 300 || i > 500;
    const holed = {
      ...lap,
      sampleCount: lap.sampleCount - 201,
      channels: Object.fromEntries(
        Object.entries(lap.channels).map(([name, values]) => [name, values.filter(kept)]),
      ),
    };
    const { time, values } = at(0.5, [...laps.slice(0, 2), holed]);
    const hole = values.effort!.findIndex(Number.isNaN);
    expect(hole).toBeGreaterThan(0);
    expect(time[hole + 1]! - time[hole]!).toBeGreaterThan(1);
  });

  it('are nothing before the first sample', () => {
    expect(
      recent(TEST_LAPS, track, { version: 0, running: null, completed: [], best: null }, traceOf),
    ).toBeNull();
  });
});
