import type { SimDefinition } from '../sim/sim';

const NOTHING: readonly never[] = [];

/** A simulator with nothing in it, for a test to fill in the part it is about. */
export function testSim(overrides: Partial<SimDefinition> = {}): SimDefinition {
  return {
    gameKey: 'testsim',
    name: 'Test Sim',
    sessionTypeNames: ['Practice', 'Race'],
    raceSessionType: 1,
    laps: {
      channels: [],
      read: () => ({ time: [], fraction: [], lines: {}, steps: {} }),
      rows: [],
      sets: [],
      singles: [],
      recent: { name: 'Recent', rows: [] },
      distributions: { charts: [], pane: { chart: '' } },
      relations: { charts: [], pane: { chart: '' } },
      conditions: [],
      measures: [],
      sectors: () => [],
      corners: () => [],
    },
    race: {
      Figures: () => null,
      Warnings: () => null,
      lapColumns: [],
      LapCells: () => null,
      useHappenings: () => NOTHING,
      charts: [],
      tabs: [],
      about: [],
    },
    stored: { charts: [], tabs: [], Frame: ({ children }) => children },
    ...overrides,
  };
}
