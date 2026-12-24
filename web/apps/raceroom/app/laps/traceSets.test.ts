import { describe, expect, it } from 'vitest';
import { lapTrace } from '@race-intelligence/shared/compare/lapTrace.ts';
import { createTrack } from '@race-intelligence/shared/compare/track.ts';
import { drive } from '@race-intelligence/shared/testing/drive.ts';
import { STORED_LAPS } from './storedLaps';
import { slope } from './quantities';

const LENGTH = 3000;
const track = createTrack(LENGTH);
const { sets, singles, rows } = STORED_LAPS;
const SPEED = 50;
const G = 9.81;

/** One lap of 60 s at constant speed, read with one of the sets. */
function read(id: string, channels: (seconds: number) => Record<string, number>) {
  const { reader } = [...sets, ...singles].find((set) => set.id === id)!;
  const [lap] = drive([{ seconds: 60 }], (time, place) => ({
    simulationTime: time,
    trackPositionFraction: place,
    speed: SPEED,
    ...channels(time - 100),
  }));
  const trace = lapTrace(reader!, track, lap!, undefined, undefined, true)!;

  return {
    calculated: trace.calculated,
    at: (key: string, seconds = 30) => trace.values[key]![Math.round((seconds / 60) * track.end)]!,
  };
}

const perWheel = (name: string, [fl, fr, rl, rr]: readonly [number, number, number, number]) => ({
  [`${name}Fl`]: fl,
  [`${name}Fr`]: fr,
  [`${name}Rl`]: rl,
  [`${name}Rr`]: rr,
});

describe('the sets of traces', () => {
  it('read every row that a lap does not have already', () => {
    const base = rows.map(({ key }) => key);

    for (const { id, reader, rows: shown } of [...sets, ...singles]) {
      const lines = Object.keys(reader?.read({}, 0).lines ?? {});
      expect(
        shown.map(({ key }) => key).filter((key) => !base.includes(key)),
        id,
      ).toEqual(lines);
    }
  });

  it('have names of their own in the address', () => {
    const ids = [...sets, ...singles].map(({ id }) => id);

    expect(new Set(ids).size).toBe(ids.length);
    expect(ids[0]).toBe('driving');
  });

  it('show everything that is in a set by itself too', () => {
    const alone = singles.flatMap((single) => single.rows.map(({ key }) => key));

    expect(sets.flatMap((set) => set.rows).filter(({ key }) => !alone.includes(key))).toEqual([]);
  });
});

describe('what is read', () => {
  it('is in the units that people use', () => {
    const tyres = read('tyres', () => ({
      ...perWheel('tyrePressure', [180, 181, 170, 171]),
      ...Object.fromEntries(
        ['Fl', 'Fr', 'Rl', 'Rr'].flatMap((wheel, i) => [
          [`tyreTemp${wheel}Inner`, 90 + i],
          [`tyreTemp${wheel}Middle`, 80 + i],
          [`tyreTemp${wheel}Outer`, 70 + i],
        ]),
      ),
    }));
    expect(tyres.at('tyrePressureRR')).toBeCloseTo(171);
    expect(tyres.at('tyreTemperatureFR')).toBeCloseTo(81);

    expect(
      read('only-tyreLoadNewtons', () => perWheel('tyreLoadNewtons', [3500, 1, 1, 1])).at(
        'tyreLoadNewtonsFL',
      ),
    ).toBeCloseTo(3.5);
    expect(
      read('only-camber', () => perWheel('camber', [-0.0524, 0, 0, 0])).at('camberFL'),
    ).toBeCloseTo(-3, 1);
    expect(
      read('only-rideHeight', () => perWheel('rideHeight', [0.06, 0, 0, 0])).at('rideHeightFL'),
    ).toBeCloseTo(60);
    // RaceRoom gives the share of the rear.
    expect(read('only-brakeBalance', () => ({ brakeBias: 0.42 })).at('brakeBalance')).toBeCloseTo(
      58,
    );
  });

  it('has the G-force that was recorded, and nothing calculated', () => {
    const lap = read('braking', () => ({ accelerationLongitudinal: -2 * G }));

    expect(lap.at('forwardG')).toBeCloseTo(-2);
    expect(lap.calculated).toEqual([]);
  });

  it('works out the G-force from the speed on a lap without it', () => {
    const lap = read('braking', (seconds) => ({ speed: 80 - 0.5 * G * seconds }));

    expect(lap.at('forwardG')).toBeCloseTo(-0.5, 2);
    expect(lap.calculated).toEqual(['forwardG']);
  });

  it('works out how fast the suspension moves, for each wheel that needs it', () => {
    const lap = read('suspension', (seconds) => ({
      ...perWheel('suspensionTravel', [0.02 + 0.001 * seconds, 0.03, 0.03, 0.03]),
      suspensionVelocityRr: 0.25,
    }));

    expect(lap.at('suspensionSpeedFL')).toBeCloseTo(1, 1);
    expect(lap.at('suspensionSpeedFR')).toBeCloseTo(0);
    expect(lap.at('suspensionSpeedRR')).toBeCloseTo(250);
    expect(lap.calculated).toEqual(['suspensionSpeedFL', 'suspensionSpeedFR', 'suspensionSpeedRL']);
  });

  it('has the slip of a wheel that locks and of one that spins', () => {
    const lap = read('wheel-slip', () => perWheel('wheelSpeed', [40, 50, 55, 50]));

    expect(lap.at('slipFL')).toBeCloseTo(-20);
    expect(lap.at('slipFR')).toBeCloseTo(0);
    expect(lap.at('slipRL')).toBeCloseTo(10);
    expect(lap.calculated).toContain('slipFL');
    expect(
      read('wheel-slip', () => ({ speed: 2, ...perWheel('wheelSpeed', [4, 4, 4, 4]) })).at(
        'slipFL',
      ),
    ).toBeNaN();
  });

  it('has the power of the engine, but does not guess at it without the torque', () => {
    const lap = read('engine', () => ({ engineTorqueNewtonMetres: 500, engineRpm: 6000 }));

    expect(lap.at('power')).toBeCloseTo(314.2, 1);
    const without = read('engine', () => ({ engineRpm: 6000 }));
    expect(without.at('power')).toBeNaN();
    expect(without.calculated).toEqual([]);
  });
});

describe('how fast something changes', () => {
  it('is measured over the samples around, and not known at the edges of a hole', () => {
    // So short a hole that a line would be drawn across it.
    const time = [0, 0.02, 0.04, 0.06, 0.21, 0.23, 0.25];

    expect([...slope([0, 2, 4, 6, 60, 61, 62], time, 0)]).toEqual([
      100,
      100,
      expect.closeTo(100),
      Number.NaN,
      Number.NaN,
      expect.closeTo(50),
      expect.closeTo(50),
    ]);
  });

  it('is known when there are ten samples a second', () => {
    expect([...slope([0, 1, 2], [32, 32.1, 32.2], 0)].some(Number.isNaN)).toBe(false);
  });

  it('is not known of one sample alone, or when the clock stands still', () => {
    expect([...slope([1], [0], 0.1)]).toEqual([Number.NaN]);
    expect([...slope([1, 2], [5, 5], 0.1)]).toEqual([Number.NaN, Number.NaN]);
  });

  it('is unknown where the values are', () => {
    expect(slope([1, Number.NaN, 3], [0, 0.02, 0.04], 0)[0]).toBeNaN();
  });
});
