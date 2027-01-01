import { GuidePanel } from '../guide/GuidePanel';
import type { SimDefinition } from '../sim/sim';

const NOTHING: readonly never[] = [];

/** A simulator with nothing in it, for a test to fill in the part it is about. */
export function testSim(overrides: Partial<SimDefinition> = {}): SimDefinition {
  return {
    gameKey: 'testsim',
    name: 'Test Sim',
    sessionTypeNames: ['Practice', 'Race'],
    raceSessionType: 1,
    carClassName: () => undefined,
    carClassGroup: () => undefined,
    pictures: {
      carClass: () => null,
      layout: () => null,
      livery: () => null,
      recorded: () => ({ livery: null, manufacturer: { logo: null, name: undefined } }),
    },
    loadGuidePanel: () => Promise.resolve(GuidePanel),
    laps: {
      channels: [],
      timing: [],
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
      figures: [],
      warnings: [],
      lapColumns: [],
      useLapCells: () => () => null,
      happenings: [],
      useHappenings: () => NOTHING,
      charts: [],
      tabs: [],
    },
    stored: { charts: [], tabs: [], Frame: ({ children }) => children(null) },
    ...overrides,
  };
}
