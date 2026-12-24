import type { ReadyTab } from '../layout/TabStore';

/** The tabs of a live session that nobody has changed. */
export const LIVE_TABS: readonly ReadyTab[] = [
  {
    id: 'race',
    name: 'Race',
    pane: {
      split: 'row',
      parts: [
        { size: 0.265, pane: { chart: 'timing' } },
        {
          size: 0.45,
          pane: {
            split: 'column',
            parts: [
              { size: 0.2, pane: { chart: 'figures' } },
              { size: 0.48, pane: { chart: 'running-lap' } },
              {
                size: 0.32,
                pane: {
                  split: 'row',
                  parts: [
                    { size: 0.5, pane: { chart: 'gaps' } },
                    { size: 0.5, pane: { chart: 'recent' } },
                  ],
                },
              },
            ],
          },
        },
        {
          size: 0.285,
          pane: {
            split: 'column',
            parts: [
              { size: 0.62, pane: { chart: 'circle-of-doom' } },
              { size: 0.38, pane: { chart: 'laps-driven' } },
            ],
          },
        },
      ],
    },
    phone: {
      always: ['figures'],
      tabs: [
        { name: 'Timing', charts: ['timing'] },
        {
          name: 'Driver',
          charts: ['circle-of-doom', 'recent', 'running-lap', 'gaps', 'laps-driven'],
        },
      ],
    },
  },
  {
    id: 'progress',
    name: 'Progress',
    pane: {
      split: 'row',
      parts: [
        {
          size: 0.62,
          pane: {
            split: 'column',
            parts: [
              { size: 0.58, pane: { chart: 'positions' } },
              { size: 0.42, pane: { chart: 'lap-times' } },
            ],
          },
        },
        {
          size: 0.38,
          pane: {
            split: 'column',
            parts: [
              { size: 0.5, pane: { chart: 'happenings' } },
              { size: 0.5, pane: { chart: 'best-sectors' } },
            ],
          },
        },
      ],
    },
  },
];
