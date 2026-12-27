import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { lapEdges, lapTrace } from '@race-intelligence/shared/compare/lapTrace.ts';
import { createTrack, placeValue } from '@race-intelligence/shared/compare/track.ts';
import { contrast, difference } from '@race-intelligence/shared/testing/colour.ts';
import { drive } from '@race-intelligence/shared/testing/drive.ts';
import { STORED_LAPS } from './storedLaps';

const LENGTH = 4000;
const track = createTrack(LENGTH);

/** Whether a place, in metres, is on one of these stretches. */
const on = (metres: number, ...stretches: readonly (readonly [number, number])[]) =>
  stretches.some(([from, to]) => metres >= from && metres < to);

/** 4 km at 50 m/s, with a corner at 1000 m, one at 2500 m, and a touch of the brakes at 1800 m. */
function driveLap(channels: (metres: number) => Record<string, number | boolean> = () => ({})) {
  const laps = drive([{ seconds: 80 }, { seconds: 80 }, { seconds: 80 }], (time, place) => {
    const metres = place * LENGTH;
    return {
      simulationTime: time,
      trackPositionFraction: place,
      sector: metres < 1300 ? 1 : metres < 2700 ? 2 : 0,
      speed: on(metres, [1000, 1200]) ? 20 + Math.abs(metres - 1100) / 10 : 50,
      brake: on(metres, [1000, 1080], [1100, 1130], [1800, 1803], [2500, 2600]) ? 0.8 : 0,
      throttle: on(metres, [990, 1150], [1153, 1162]) ? 0.2 : 1,
      steering: 0.1,
      gear: on(metres, [1040, 1045]) ? 0 : metres < 1042 ? 5 : 3,
      ...channels(metres),
    };
  });

  return lapTrace(STORED_LAPS, track, laps[1]!, lapEdges(laps[0]!).tail, lapEdges(laps[2]!).head)!;
}

const lap = driveLap();
const position = (metres: number) => Math.round((metres / LENGTH) * track.end);
const measure = (name: string, from: number, to: number, of = lap) =>
  STORED_LAPS.measures
    .find((candidate) => candidate.name === name)!
    .of(of, position(from), position(to));
const metres = (at: number | null) => (at === null ? null : placeValue(track, at));

describe("RaceRoom's channels", () => {
  it('are shown in the units a driver uses', () => {
    const at = position(500);

    expect(lap.values.speed![at]).toBeCloseTo(180, 3);
    expect(lap.values.throttle![at]).toBe(100);
    expect(lap.values.steering![at]).toBeCloseTo(10, 3);
  });

  it('leave out neutral while the gear changes', () => {
    expect([...new Set(lap.values.gear)]).toEqual([5, 3]);
  });

  it('have no gear in reverse, nor in neutral after it', () => {
    const channels = {
      simulationTime: [0, 1, 2, 3, 4],
      trackPositionFraction: [0, 0.1, 0.2, 0.3, 0.4],
      gear: [2, 0, -1, 0, 1],
    };
    expect([...Float64Array.from(STORED_LAPS.read(channels, 5).steps.gear!)]).toEqual([
      2,
      2,
      NaN,
      NaN,
      1,
    ]);
  });

  it('are a gap, and not zero, when a recording does not have them', () => {
    expect(lap.values.abs!.every(Number.isNaN)).toBe(true);
  });

  it('tell where the driver aids worked', () => {
    const { abs, tractionControl } = driveLap((at) => ({
      absActive: on(at, [1010, 1050]),
      tractionControlActive: on(at, [1160, 1200]),
    })).values;

    expect([abs![position(1030)], abs![position(1100)]]).toEqual([1, 0]);
    expect([tractionControl![position(1030)], tractionControl![position(1180)]]).toEqual([0, 1]);
  });

  it('give the two places where a sector starts, and not the line', () => {
    const starts = STORED_LAPS.sectors(lap).map((at) => placeValue(track, at));

    expect(starts).toHaveLength(2);
    expect(starts[0]).toBeCloseTo(1300, -1);
    expect(starts[1]).toBeCloseTo(2700, -1);
  });
});

describe('where a new corner starts', () => {
  it('is 30 m before the brakes, once for a corner braked for twice, and never for a touch', () => {
    const corners = STORED_LAPS.corners(lap, track.metresPerStep).map((at) =>
      placeValue(track, at),
    );

    expect(corners).toHaveLength(2);
    expect(corners[0]).toBeCloseTo(970, -1);
    expect(corners[1]).toBeCloseTo(2470, -1);
  });
});

describe('the measurements of a part of the lap', () => {
  it('find where the driver brakes', () => {
    expect(metres(measure('Braking starts at', 900, 1200))).toBeCloseTo(1000, -1);
  });

  it('find it also when that was before the part', () => {
    expect(metres(measure('Braking starts at', 1040, 1200))).toBeCloseTo(1000, -1);
  });

  it('do not count a touch of the pedal as braking', () => {
    expect(measure('Braking starts at', 1700, 1900)).toBeNull();
  });

  it('find the lowest speed', () => {
    expect(measure('Lowest speed', 900, 1200)).toBeCloseTo(72, 0);
  });

  it('find where full throttle holds, and not where it only starts', () => {
    expect(metres(measure('Full throttle from', 900, 1300))).toBeCloseTo(1162, -1);
  });

  it('have none when the driver never gets there', () => {
    expect(measure('Full throttle from', 1000, 1140)).toBeNull();
  });

  it('give the speed at the end', () => {
    expect(measure('Speed at the end', 900, 1300)).toBeCloseTo(180, 0);
  });
});

describe('the colours of the channels', () => {
  const read = (path: string) => readFileSync(resolve(__dirname, path), 'utf8');
  const colour = (stylesheet: string, name: string) =>
    new RegExp(`--${name}: (#\\w{6});`).exec(stylesheet)![1]!;
  const own = read('../channels.css');
  const shared = read('../../../../packages/shared/src/ui/tokens.css');

  it.each(['brake', 'throttle'])('stand out from the background: %s', (name) => {
    expect(contrast(colour(own, name), colour(shared, 'ground'))).toBeGreaterThanOrEqual(3);
  });

  it.each(['brake', 'throttle'])('are not taken for time lost or won: %s', (name) => {
    for (const meaning of ['lost', 'won']) {
      expect(difference(colour(own, name), colour(shared, meaning), 'normal')).toBeGreaterThan(15);
    }
  });
});
