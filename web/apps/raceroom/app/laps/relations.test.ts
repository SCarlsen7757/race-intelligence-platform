import { describe, expect, it } from 'vitest';
import { pointsOf } from '@race-intelligence/shared/compare/relation.ts';
import { STORED_LAPS } from './storedLaps';

const relation = (id: string) =>
  STORED_LAPS.relations.charts.find((chart) => chart.id === `scatter-${id}`)!;
const WHEELS = ['Fl', 'Fr', 'Rl', 'Rr'];
const every = (name: string, values: readonly number[]) =>
  Object.fromEntries(WHEELS.map((wheel) => [`${name}${wheel}`, values]));

describe('one value against another', () => {
  it('has the slip only while the pedal is pressed', () => {
    const columns = {
      simulationTime: [0, 1, 2],
      trackPositionFraction: [0, 0.1, 0.2],
      speed: [50, 50, 50],
      brake: [1, 0, 0],
      throttle: [0, 0.2, 1],
      ...every('wheelSpeed', [45, 50, 55]),
    };
    const points = (id: string) => {
      const { reader, plots, when } = relation(id);
      return pointsOf(reader.read(columns, 3), plots[0]!, () => true, when);
    };

    expect(points('slip-braking').x[0]).toBeCloseTo(180);
    expect([...points('slip-braking').y].map(Math.round)).toEqual([-10]);
    expect([...points('slip-accelerating').y].map(Math.round)).toEqual([10]);
  });

  it('has the height of each end halfway between its wheels', () => {
    const { lines } = relation('ride-height').reader.read(
      {
        speed: [10],
        rideHeightFl: [0.05],
        rideHeightFr: [0.07],
        rideHeightRl: [0.08],
        rideHeightRr: [0.08],
      },
      1,
    );
    expect(lines.heightFront![0]).toBeCloseTo(60);
    expect(lines.heightRear![0]).toBeCloseTo(80);
  });

  it('finds every series it is drawn from, and says what was calculated', () => {
    for (const { id, plots, reader, when } of STORED_LAPS.relations.charts) {
      const reading = reader.read(
        Object.fromEntries(reader.channels.map((channel) => [channel, [10, 10.01, 10.02]])),
        3,
      );
      expect(when === undefined || reading.lines[when.series]?.length === 3, id).toBe(true);
      for (const { x, y } of plots) {
        expect(reading.lines[x], `${id} ${x}`).toHaveLength(3);
        expect(reading.lines[y], `${id} ${y}`).toHaveLength(3);
      }
      expect(reading.calculated!.length > 0, id).toBe(id.includes('slip') || id.includes('power'));
    }
  });
});
