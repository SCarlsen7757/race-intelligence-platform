import { createTrack } from '@race-intelligence/shared/compare/track.ts';
import { lapTrace } from '@race-intelligence/shared/compare/lapTrace.ts';
import type { RecordedLap } from '@race-intelligence/shared/compare/simLaps.ts';
import { recent } from '@race-intelligence/shared/race/recent.ts';
import { drive, type DrivenLap } from '@race-intelligence/shared/testing/drive.ts';
import { describe, expect, it } from 'vitest';
import type { FocusFrame } from '../telemetry/contracts';
import { LapRecorder } from './LapRecorder';
import { STORED_LAPS } from './storedLaps';

const track = createTrack(2000);

/** What a collector sends while these laps are driven. The first is lap 1. */
function frames(laps: readonly DrivenLap[]): FocusFrame[] {
  return drive(laps, (clock, place) => ({ clock, place })).flatMap(({ lapNumber, channels }) =>
    channels.clock!.map((clock, i) => ({
      driverKey: 'id:1',
      capturedAtUtc: '2026-01-01T12:00:00Z',
      simulationTime: clock as number,
      trackPositionFraction: channels.place![i] as number,
      lapNumber,
      sector: 1,
      speedMetersPerSecond: 50,
      brake: 0.5,
      steering: 0,
      engineRpm: 7000,
      fuelLeftLiters: 40,
      brakePressureKiloNewtons: [],
    })),
  );
}

const records = (...laps: readonly (readonly [number, number, boolean?])[]) =>
  laps.map(([lapNumber, seconds, valid = true]) => ({
    lapNumber,
    lapTimeMs: seconds * 1000,
    sectorMs: [],
    valid,
  }));

const trace = (recorded: RecordedLap) =>
  lapTrace(STORED_LAPS, track, recorded.lap, recorded.before, recorded.after)!;

const drivenBy = (recorder: LapRecorder, sent: readonly FocusFrame[]) =>
  sent.forEach((frame) => recorder.push(frame));

describe('LapRecorder', () => {
  const laps = [{ seconds: 10 }, { seconds: 12 }, { seconds: 11 }, { seconds: 11.5 }];
  const times = records([1, 10], [2, 12], [3, 11]);

  it('keeps the fastest lap that was seen from line to line', () => {
    const recorder = new LapRecorder();
    for (const frame of frames(laps)) {
      recorder.push(frame);
      recorder.settle(times.filter(({ lapNumber }) => lapNumber < frame.lapNumber));
    }

    // Lap 1 was faster, but nobody saw it cross the line.
    expect(recorder.best!.recorded.lap.lapNumber).toBe(3);
    const best = trace(recorder.best!.recorded);
    expect(best.complete).toBe(true);
    expect(best.elapsed.at(-1)).toBeCloseTo(11, 2);
    expect(best.values.speed![500]).toBeCloseTo(180);
    expect(best.values.brake![500]).toBeCloseTo(50);
  });

  it('waits for the lap time when the samples come first', () => {
    const recorder = new LapRecorder();
    const sent = frames(laps.slice(0, 3));
    drivenBy(recorder, sent);
    expect(recorder.best).toBeNull();

    recorder.settle(times);
    expect(recorder.best!.recorded.lap.lapNumber).toBe(2);
  });

  it('leaves out a lap that was not valid, but not one nobody judged', () => {
    const invalid = new LapRecorder();
    drivenBy(invalid, frames(laps.slice(0, 3)));
    invalid.settle(records([2, 12, false]));
    expect(invalid.best).toBeNull();

    const unknown = new LapRecorder();
    drivenBy(unknown, frames(laps.slice(0, 3)));
    unknown.settle([{ lapNumber: 2, lapTimeMs: 12_000, sectorMs: [] }]);
    expect(unknown.best).not.toBeNull();
  });

  it('has the two laps before the one in progress, also when they do not count', () => {
    const recorder = new LapRecorder();
    const numbers = () => recorder.completed.map(({ lap }) => lap.lapNumber);
    drivenBy(recorder, frames(laps.slice(0, 1)));
    expect(numbers()).toEqual([]);

    drivenBy(
      recorder,
      frames([...laps.slice(0, 3), laps[0]!]).slice(frames(laps.slice(0, 1)).length),
    );
    recorder.settle(records([2, 12, false], [3, 12, false]));
    expect(numbers()).toEqual([3, 2]);
    expect(trace(recorder.completed[0]!).elapsed[500]).toBeGreaterThan(1);

    recorder.stop();
    expect(numbers()).toEqual([]);
  });

  it('leaves out a lap with a hole in it', () => {
    const recorder = new LapRecorder();
    const all = frames(laps.slice(0, 3));
    drivenBy(
      recorder,
      all.filter(
        ({ lapNumber, trackPositionFraction: at }) => lapNumber !== 2 || at! < 0.4 || at! > 0.5,
      ),
    );
    recorder.settle(times);

    expect(recorder.best).toBeNull();
  });

  it('shows the running lap from the line, and says when it was joined part-way', () => {
    const recorder = new LapRecorder();
    const sent = frames(laps.slice(0, 2)).filter(
      ({ lapNumber, trackPositionFraction: at }) => lapNumber === 1 || at! < 0.5,
    );
    drivenBy(recorder, sent.slice(100, 300));
    expect(trace(recorder.running!).started).toBe(false);

    drivenBy(recorder, sent.slice(300));
    const running = trace(recorder.running!);
    expect(running.started).toBe(true);
    expect(running.elapsed[0]).toBe(0);
    expect(running.elapsed[250]).toBeCloseTo(3, 1);
    expect(running.elapsed[700]).toBeNaN();
  });

  it('keeps the best lap when the stream stops, and starts the running lap again', () => {
    const recorder = new LapRecorder();
    drivenBy(recorder, frames(laps.slice(0, 3)));
    recorder.settle(times);
    recorder.stop();

    expect(recorder.running).toBeNull();
    expect(recorder.best).not.toBeNull();
  });

  it('does not give a lap the time of the same lap in an earlier run', () => {
    const recorder = new LapRecorder();
    drivenBy(recorder, frames(laps.slice(0, 3)));
    recorder.settle(records([2, 12]));
    const { best } = recorder;

    drivenBy(recorder, frames([{ seconds: 14 }, { seconds: 14 }, { seconds: 14 }]));
    recorder.settle(records([2, 14]));
    expect(recorder.best).toBe(best);
  });

  it('has the last ten seconds, also of a car that is parked', () => {
    const recorder = new LapRecorder();
    const [frame] = frames(laps.slice(0, 1));
    for (let i = 0; i < 40_000; i++) {
      recorder.push({ ...frame!, simulationTime: 100 + i / 60, brake: i });
    }

    const { time, channels } = recorder.recent;
    expect(time.at(-1)! - time[0]!).toBeCloseTo(10, 1);
    expect(channels.brake!.at(-1)).toBe(39_999);
    expect(recorder.version).toBeGreaterThanOrEqual(40_000);
  });

  it('leaves the last seconds as they were read, also when a series is asked for later', () => {
    const recorder = new LapRecorder();
    const [frame] = frames(laps.slice(0, 1));
    const drive = (from: number, to: number) => {
      for (let i = from; i < to; i++) {
        recorder.push({ ...frame!, simulationTime: i / 60, brake: i / 10_000 });
      }
    };
    drive(0, 900);
    const read = recent(STORED_LAPS, track, recorder, trace)!;
    // Long enough for the recorder to throw away what was read.
    drive(900, 3000);

    const { values, reference } = read.of('brake')!;
    expect(values.length).toBe(read.time.length);
    expect(reference.length).toBe(read.time.length);
    expect(values.at(-1)).toBeCloseTo(8.99);
    expect(read.of('brake')!.values).toBe(values);
    expect(read.of('nothing')).toBeUndefined();
  });

  /** The session can start again while the driver is in the garage. */
  it('begins another lap when the clock is back after an interruption', () => {
    const recorder = new LapRecorder();
    const [frame] = frames([{ seconds: 1 }]);
    recorder.push({ ...frame!, simulationTime: 100 });
    recorder.push({ ...frame!, simulationTime: 101 });

    recorder.interrupt();
    recorder.push({ ...frame!, simulationTime: 102 });
    expect(recorder.running!.lap.sampleCount).toBe(3);

    recorder.interrupt();
    recorder.push({ ...frame!, simulationTime: 5 });
    expect(recorder.running!.lap.sampleCount).toBe(1);
  });

  it('stops growing when a car is parked', () => {
    const recorder = new LapRecorder();
    const [frame] = frames([{ seconds: 1 }]);
    for (let i = 0; i < 40_000; i++) {
      recorder.push({ ...frame!, simulationTime: i / 60 });
    }

    expect(recorder.running!.lap.sampleCount).toBe(36_000);
  });
});
