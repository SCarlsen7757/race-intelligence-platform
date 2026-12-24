import { describe, expect, it } from 'vitest';
import { lapTrace } from '../compare/lapTrace';
import type { LapTrace, RecordedLap, RecordedLaps } from '../compare/simLaps';
import { createTrack } from '../compare/track';
import type { StoredLapSamples } from '../history/contracts';
import { driveTestLaps, TEST_LAPS } from '../testing/testLaps';
import { recent, RECENT_SECONDS } from './recent';

const track = createTrack(2000);
const traceOf = ({ lap, before, after }: RecordedLap): LapTrace | null =>
  lapTrace(TEST_LAPS, track, lap, before, after);

/** Lap 1 has 0 to 100 round the lap, lap 2 has 1000 more, and so on. */
const laps: readonly StoredLapSamples[] = driveTestLaps([
  { seconds: 20 },
  { seconds: 30 },
  { seconds: 25 },
]).map((lap) => ({
  ...lap,
  channels: {
    ...lap.channels,
    effort: lap.channels.effort!.map((value) => Number(value) + 1000 * lap.lapNumber),
  },
}));
const NOTHING: RecordedLaps = {
  version: 1,
  running: null,
  completed: [],
  best: null,
  recent: { time: [], lapNumber: [], channels: {} },
};
const whole = (lap: StoredLapSamples): RecordedLap => ({
  lap,
  before: undefined,
  after: undefined,
});

/** What there is when this share of the last of these laps has been driven. */
function at(
  share: number,
  driven: readonly StoredLapSamples[] = laps,
  /** The counter changes this many samples after the line, or before it. */
  late = 0,
) {
  const samples = driven.flatMap(({ lapNumber, sampleCount, channels }, lap) => {
    const count = lap === driven.length - 1 ? Math.round(sampleCount * share) : sampleCount;
    return Array.from({ length: count }, (_, i) => ({
      lapNumber,
      ...Object.fromEntries(Object.entries(channels).map(([name, values]) => [name, values[i]])),
    })) as { lapNumber: number; clock: number; place: number; effort: number }[];
  });
  const from = samples.findIndex(({ clock }) => clock >= samples.at(-1)!.clock - RECENT_SECONDS);
  const list = <Key extends 'lapNumber' | 'clock' | 'place' | 'effort'>(key: Key, shift = 0) =>
    samples.map((_, i) => (samples[i - shift] ?? samples.at(-1)!)[key]).slice(from);

  const last = recent(
    TEST_LAPS,
    track,
    {
      ...NOTHING,
      completed: driven.slice(0, -1).reverse().slice(0, 2).map(whole),
      recent: {
        time: list('clock'),
        lapNumber: list('lapNumber', late),
        channels: { clock: list('clock'), place: list('place'), effort: list('effort') },
      },
    },
    traceOf,
  )!;
  const { values, reference } = last.of('effort')!;

  return {
    time: last.time,
    compared: last.compared,
    values: { effort: values },
    reference: { effort: reference },
  };
}

describe('the last seconds', () => {
  it('end now and go ten seconds back', () => {
    const { time } = at(0.6);
    expect(time.at(-1)).toBe(0);
    expect(time[0]).toBeCloseTo(-10, 1);
    expect(time).toEqual(time.toSorted((a, b) => a - b));
  });

  it('are compared with the same places on the lap before, whatever the pace', () => {
    const { values, reference } = at(0.6);
    values.effort.forEach((value, i) => expect(reference.effort[i]).toBeCloseTo(value - 1000, 1));
  });

  it('are compared with the lap before that one, for what was driven before the line', () => {
    const { time, values, reference } = at(0.2);
    // Lap 3 began five seconds ago.
    const lap = (moment: number) => {
      const i = time.findIndex((each) => each >= moment);
      return [values.effort[i]!, reference.effort[i]!].map((value) => Math.floor(value / 1000));
    };
    expect(lap(-7)).toEqual([2, 1]);
    expect(lap(-3)).toEqual([3, 2]);
  });

  it.each([-5, 5])('are not misled by a lap counter that is %i samples off', (late) => {
    for (const share of [0.005, 0.1]) {
      const { values, reference } = at(share, laps, late);
      values.effort.forEach((value, i) => {
        const other = reference.effort[i]!;
        if (!Number.isNaN(other)) {
          expect(other).toBeCloseTo(value - 1000, 0);
        }
      });
      expect(reference.effort.filter(Number.isNaN).length).toBeLessThan(15);
    }
  });

  it('are not compared with another lap when the one before was not seen', () => {
    const { reference } = at(0.6, [laps[0]!, laps[2]!]);
    expect(reference.effort.every(Number.isNaN)).toBe(true);
  });

  it('know the lap before also when a car does not report what is shown', () => {
    const without = laps.map((lap) => ({
      ...lap,
      channels: { ...lap.channels, effort: new Array<null>(lap.sampleCount).fill(null) },
    }));
    const { compared, reference } = at(0.6, without);
    expect(reference.effort.every(Number.isNaN)).toBe(true);
    expect(compared).toBe(true);
  });

  it('go on while the car stands still', () => {
    const still = laps.map((lap) => ({
      ...lap,
      channels: { ...lap.channels, place: new Array<number>(lap.sampleCount).fill(0.3) },
    }));
    const { time, values } = at(1, still);
    expect(time.length).toBeGreaterThan(400);
    expect(new Set(values.effort).size).toBeGreaterThan(400);
  });

  it('have nothing to be compared with on the first lap', () => {
    const { compared, values, reference } = at(0.6, laps.slice(0, 1));
    expect(compared).toBe(false);
    expect(values.effort.every(Number.isFinite)).toBe(true);
    expect(reference.effort.every(Number.isNaN)).toBe(true);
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
    const hole = values.effort.findIndex(Number.isNaN);
    expect(hole).toBeGreaterThan(0);
    expect(time[hole + 1]! - time[hole]!).toBeGreaterThan(1);
  });

  it('are nothing before the first sample', () => {
    expect(recent(TEST_LAPS, track, NOTHING, traceOf)).toBeNull();
  });
});
