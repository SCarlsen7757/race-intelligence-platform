import type { ReadyTab } from '@race-intelligence/shared/layout/TabStore.ts';

const row = (...charts: readonly string[]) => ({
  split: 'row' as const,
  parts: charts.map((chart) => ({ size: 1 / charts.length, pane: { chart } })),
});

/** The ready-made tab to be read from across the room. */
export const BOARD_TAB: ReadyTab = {
  id: 'board',
  name: 'Pit board',
  pane: {
    split: 'column',
    parts: [
      { size: 0.18, pane: { chart: 'board-warnings' } },
      { size: 0.41, pane: row('board-position', 'board-laps-left', 'board-fuel') },
      { size: 0.41, pane: row('board-ahead', 'board-behind', 'board-last-lap') },
    ],
  },
};
