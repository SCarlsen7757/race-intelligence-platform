import type { SimDefinition } from '../sim/sim';

/** A simulator with nothing in it, for a test to fill in the part it is about. */
export function testSim(overrides: Partial<SimDefinition> = {}): SimDefinition {
  return {
    gameKey: 'testsim',
    name: 'Test Sim',
    panels: [],
    defaultWall: [],
    sessionTypeNames: ['Practice', 'Race'],
    raceSessionType: 1,
    laps: {
      channels: [],
      read: () => ({ time: [], fraction: [], lines: {}, steps: {} }),
      rows: [],
      recent: { name: 'Recent', rows: [] },
      measures: [],
      sectors: () => [],
      corners: () => [],
    },
    race: {
      Figures: () => null,
      Warnings: () => null,
      lapColumns: [],
      LapCells: () => null,
      charts: [],
      tabs: [],
      about: [],
    },
    ...overrides,
  };
}
