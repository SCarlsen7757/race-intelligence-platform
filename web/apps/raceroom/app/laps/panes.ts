import type { Pane } from '@race-intelligence/shared/layout/pane.ts';

/** Charts below each other, with the share of the height that each has. */
export const column = (size: number, charts: Readonly<Record<string, number>>) => ({
  size,
  pane: {
    split: 'column',
    parts: Object.entries(charts).map(([chart, share]) => ({ size: share, pane: { chart } })),
  } satisfies Pane,
});
