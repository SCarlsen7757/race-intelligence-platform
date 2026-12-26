import { describe, expect, it } from 'vitest';
import type { TowerRow } from '../live/contracts';
import { carClasses, classLabel, placesInClass } from './classes';

const NO_GROUPS = () => undefined;
/** The classes 20 and 30 count as one. */
const TOGETHER = (id: string) =>
  id === '20' || id === '30' ? { id: '20', name: 'GT', size: 2 } : undefined;

const cars = (...ids: readonly (string | null)[]) =>
  ids.map((simCarClassId) => ({ simCarClassId }));

describe('classes', () => {
  it('have the same order whoever leads, and none when there is only one', () => {
    const field = cars('1703', '253');

    expect([...carClasses(field, NO_GROUPS)]).toEqual([
      ['253', 0],
      ['1703', 1],
    ]);
    expect(carClasses(field.toReversed(), NO_GROUPS)).toEqual(carClasses(field, NO_GROUPS));
    expect(carClasses(cars('253', null, '253'), NO_GROUPS).size).toBe(0);
  });

  it('have the same number in a group, also when only one of them is there', () => {
    expect([...carClasses(cars('30', '25', '20', '9'), TOGETHER)]).toEqual([
      ['9', 0],
      ['20', 1],
      ['25', 2],
      ['30', 1],
    ]);
    // Nobody gets another colour when the last one of 20 leaves.
    expect([...carClasses(cars('30', '25', '9'), TOGETHER)]).toEqual([
      ['9', 0],
      ['25', 2],
      ['30', 1],
    ]);
    // They still have logos of their own to explain.
    expect([...carClasses(cars('30', '20'), TOGETHER)]).toEqual([
      ['20', 0],
      ['30', 0],
    ]);
  });

  it('are called after their group and then themselves', () => {
    const sim = {
      carClassGroup: TOGETHER,
      carClassName: (id: string) => ({ 9: 'Hypercars', 20: 'GT', 30: 'DTM' })[id],
    };

    expect(['9', '20', '30', '40', null].map((id) => classLabel(sim, id))).toEqual([
      'Hypercars',
      'GT',
      'GT, DTM',
      undefined,
      undefined,
    ]);
  });
});

describe('the place in a class', () => {
  const row = (
    position: number | null,
    simCarClassId: string | null,
    positionInClass?: number,
  ): TowerRow => ({
    driverKey: `${position}`,
    displayName: '',
    isComputer: false,
    position,
    simCarClassId,
    ...(positionInClass !== undefined && { positionInClass }),
    currentSectorMs: [],
    previousSectorMs: [],
    bestSectorMs: [],
    pitStopStatus: 0,
    finishStatus: 0,
    tier: 'Observed',
  });

  it('is counted in a group, and otherwise the one of the simulator', () => {
    const rows = [
      row(3, '30', 1),
      row(1, '9', 1),
      row(2, '20', 1),
      row(4, '9', 7),
      row(5, '20', 2),
    ];

    expect([...placesInClass(rows, TOGETHER)].sort()).toEqual([
      ['1', 1],
      ['2', 1],
      ['3', 2],
      ['4', 7],
      ['5', 3],
    ]);
    expect(placesInClass(rows, NO_GROUPS).get('5')).toBe(2);
  });

  it('is not known in a group behind somebody who is missing', () => {
    const rows = [row(1, '20', 1), row(3, '30', 1), row(4, '9', 2), row(null, '20', 3)];

    expect([...placesInClass(rows, TOGETHER)].sort()).toEqual([
      ['1', 1],
      ['4', 2],
    ]);
  });

  it('is not known in a group behind somebody without a class', () => {
    const rows = [row(1, '20', 1), row(2, null), row(3, '30', 1), row(4, '9', 1)];

    expect([...placesInClass(rows, TOGETHER)].sort()).toEqual([
      ['1', 1],
      ['4', 1],
    ]);
  });

  it('is the one of the simulator in a group of one', () => {
    const renamed = () => ({ id: '20', name: 'GT', size: 1 });

    expect([...placesInClass([row(5, '20', 3)], renamed)]).toEqual([['5', 3]]);
  });
});
