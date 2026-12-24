import { describe, expect, it } from 'vitest';
import { fastFrame } from '../testing/fastFrame';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import { CarHistory, changePerLap, isKnown, lastChange, ofLaps, lastStep } from './CarHistory';

const START = Date.UTC(2026, 0, 1);

/** One sample a second. `at` is the lap with its part, and a lap takes 50 s. */
class Drive {
  readonly car = new CarHistory();
  private seconds = 0;

  sample(at: number, values: RaceRoomSample = {}, lapNumber = Math.floor(at)) {
    this.seconds++;
    this.car.push({
      capturedAtUtc: new Date(START + this.seconds * 1000).toISOString(),
      sample: {
        simulationTime: this.seconds,
        lapNumber,
        trackPositionFraction: at - Math.floor(at),
        ...values,
      },
    });
  }

  drive(from: number, to: number, valuesAt: (at: number) => RaceRoomSample) {
    for (let at = from; at < to; at += 0.02) {
      this.sample(at, valuesAt(at));
    }
  }

  restart() {
    this.seconds = 0;
  }

  get samples() {
    return this.car.samples;
  }

  known = (name: 'tyreWearFl' | 'fuelLeft') =>
    this.samples.channels[name]
      .slice(0, this.samples.count)
      .filter((value) => !Number.isNaN(value));
}

const wear = (at: number) => ({ tyreWearFl: 0.02 * (at - 1), fuelLeft: 40 - 2 * at });

describe('the history of a car', () => {
  it('is by place, and goes on when the counter and the place change apart', () => {
    const drive = new Drive();
    drive.sample(1.97);
    drive.sample(1.99, {}, 2); // counted too early, and would be a lap ahead
    drive.sample(2.01, {}, 1); // counted too late, and would be a lap behind
    drive.sample(2.03);
    expect(drive.samples.laps).toEqual([1.97, 2.03]);
  });

  it('has a hole for what a car does not report, and not a zero', () => {
    const drive = new Drive();
    drive.sample(1.5, { tyreWearFl: 0.1 });
    drive.sample(1.52, {});
    expect(drive.samples.channels.tyreWearFl).toEqual([0.1, Number.NaN]);
    expect(isKnown(drive.samples, 'tyreWearFl')).toBe(true);
    expect(isKnown(drive.samples, 'tyreWearFr')).toBe(false);
  });

  it('takes the same sample once', () => {
    const drive = new Drive();
    const message = {
      driverKey: 'me',
      capturedAtUtc: '2026-01-01T00:00:00Z',
      operatingWindows: [],
      sample: { simulationTime: 5, lapNumber: 1, trackPositionFraction: 0.5 },
    };
    drive.car.push(message);
    drive.car.push(message);
    expect(drive.samples.count).toBe(1);
  });

  it('starts again with a new run, also when the clock goes on', () => {
    const drive = new Drive();
    drive.drive(3.5, 4.5, wear);
    drive.restart();
    drive.drive(1.1, 1.3, wear);
    expect(drive.samples.laps[0]).toBeCloseTo(1.1);

    drive.drive(3.5, 4.5, wear);
    drive.sample(1.2, wear(1.2));
    expect(drive.samples.laps).toEqual([1.2]);
  });

  it('forgets the grid once the car is over the line', () => {
    // The lap counter says 1 on both sides of the line at the start.
    const drive = new Drive();
    drive.sample(1.985);
    drive.sample(1.01);
    drive.sample(1.05);
    expect(drive.samples.laps).toEqual([1.05]);
  });

  it('keeps the laps before the one on which the car was moved to the pits', () => {
    const drive = new Drive();
    const full = (at: number) => ({ ...wear(at), tyreWearFl: 0.05 * at });
    drive.drive(1.1, 3.6, full);
    const before = drive.samples;
    drive.drive(3.05, 3.3, wear);

    const { laps, count, services } = drive.samples;
    expect(count).toBe(laps.length);
    expect(laps[0]).toBeCloseTo(1.1);
    expect(laps.every((at, i) => i === 0 || at > laps[i - 1]!)).toBe(true);
    expect(laps.at(-1)).toBeCloseTo(3.29, 1);
    // The tyres were changed there.
    expect(services.map((at) => laps[at])).toEqual([expect.closeTo(3.05)]);
    expect(before.laps.at(-1), 'somebody may still be reading it').toBeCloseTo(3.58);
  });

  it('has a hole while nobody follows the car', () => {
    const drive = new Drive();
    drive.car.interrupt();
    expect(drive.samples.count).toBe(0);
    drive.sample(1.5, wear(1.5));
    drive.car.interrupt();
    drive.car.interrupt();
    drive.sample(3.5, wear(3.5));
    expect(drive.samples.channels.fuelLeft).toEqual([37, Number.NaN, 33]);
    expect(drive.samples.services).toEqual([]);
  });

  it('keeps the hardest braking between two samples', () => {
    const drive = new Drive();
    const pressed = (...brakePressureKiloNewtons: (number | null)[]) =>
      drive.car.brake(fastFrame({ brakePressureKiloNewtons }));
    pressed(3, 3, 2, null);
    pressed(8, 7, 5, null);
    pressed(0, 0, 0, null);
    drive.sample(1.5, { brakePressureFl: 0, brakePressureRr: 0 });
    drive.sample(1.52, { brakePressureFl: 1 });
    expect(drive.samples.channels.brakePressureFl).toEqual([8, 1]);
    expect(drive.samples.channels.brakePressureRl).toEqual([5, Number.NaN]);
    expect(drive.samples.channels.brakePressureRr).toEqual([0, Number.NaN]);
  });

  it('keeps braking on the lap it was done on, and forgets it when nobody follows the car', () => {
    const drive = new Drive();
    const pressed = (lapNumber: number, front: number) =>
      drive.car.brake(fastFrame({ lapNumber, brakePressureKiloNewtons: [front, 0, 0, 0] }));
    drive.sample(1.95);
    pressed(1, 9);
    pressed(2, 1);
    drive.sample(2.04);
    expect(drive.samples.channels.brakePressureFl).toEqual([9, 1]);

    pressed(2, 8);
    drive.car.interrupt();
    drive.sample(2.5);
    pressed(5, 2);
    drive.sample(5.5);
    expect(drive.samples.channels.brakePressureFl.slice(3)).toEqual([Number.NaN, 2]);
  });

  it('gives a new object for each sample, so that the screen sees it', () => {
    const drive = new Drive();
    drive.sample(1.5);
    const before = drive.samples;
    drive.sample(1.52);
    expect(drive.samples).not.toBe(before);
  });
});

describe('the change in a lap', () => {
  it('is known after one lap, and counts from the last stop', () => {
    const drive = new Drive();
    drive.drive(1.1, 1.9, wear);
    expect(changePerLap(drive.samples, drive.samples.channels.tyreWearFl)).toBeNull();
    drive.drive(1.9, 6.5, wear);
    expect(changePerLap(drive.samples, drive.samples.channels.tyreWearFl)).toBeCloseTo(0.02);

    // New tyres, that wear twice as fast.
    drive.drive(6.5, 7.3, (at) => ({ tyreWearFl: 0.04 * (at - 6.5) }));
    expect(drive.samples.services).toHaveLength(1);
    expect(drive.samples.laps[drive.samples.services[0]!]).toBeCloseTo(6.5);
    expect(changePerLap(drive.samples, drive.samples.channels.tyreWearFl)).toBeNull();
    drive.drive(7.3, 8.5, (at) => ({ tyreWearFl: 0.04 * (at - 6.5) }));
    expect(changePerLap(drive.samples, drive.samples.channels.tyreWearFl)).toBeCloseTo(0.04);
  });

  it('is of the last five laps', () => {
    const drive = new Drive();
    drive.drive(1.1, 3, (at) => ({ tyreWearFl: 0.1 * at }));
    drive.drive(3, 10, (at) => ({ tyreWearFl: 0.3 + 0.01 * (at - 3) }));
    expect(changePerLap(drive.samples, drive.samples.channels.tyreWearFl)).toBeCloseTo(0.01);
  });

  it('counts more fuel as a stop', () => {
    const drive = new Drive();
    drive.sample(1.5, { fuelLeft: 10 });
    drive.sample(1.52, { fuelLeft: 10.4 });
    drive.sample(1.54, { fuelLeft: 12 });
    expect(drive.samples.services).toEqual([2]);
  });
});

it('a number for each lap is a step, with a hole where a lap is missing', () => {
  const values = [300, 500, 400, 350, Number.NaN, 450];
  const laps = [1.2, 1.5, 1.9, 2.5, 3.5, 4.5];
  const samples = { count: 6, laps, channels: {} as never, services: [] };
  expect(ofLaps(samples, values, 'highest')).toEqual({
    laps: [1, 2, 2, 3, 4, 4, 4.5],
    values: [500, 500, 350, 350, Number.NaN, 450, 450],
  });
  expect(ofLaps(samples, values, 'average').values[0]).toBe(400);
});

it('a lap that was hardly begun has no number of its own afterwards, but it has while it is driven', () => {
  const samples = { count: 3, laps: [1.5, 2.5, 3.4], channels: {} as never, services: [] };
  const values = [300, 500, 900];
  expect(lastStep(ofLaps(samples, values, 'highest'))).toBe(900);
  const steps = ofLaps(samples, values, 'highest', true);

  expect(steps).toEqual({ laps: [1, 2, 2, 3], values: [300, 300, 500, 500] });
  expect(lastStep(steps)).toBe(500);
  expect(lastStep(steps, 2)).toBe(500);
  expect(lastStep(steps, 3), 'not that of the lap before').toBeNaN();
});

it('a setting knows what it was before, and until which lap', () => {
  const drive = new Drive();
  drive.sample(1.5, { absSetting: 5 });
  expect(lastChange(drive.samples, 'absSetting')).toBeNull();
  drive.sample(3.5, { absSetting: 4 });
  drive.sample(3.6, {});
  drive.sample(5.5, { absSetting: 4 });
  expect(lastChange(drive.samples, 'absSetting')).toEqual({ from: 5, lap: 3 });
});
