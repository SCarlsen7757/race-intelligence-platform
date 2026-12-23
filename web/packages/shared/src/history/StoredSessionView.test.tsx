import { fireEvent, render, screen } from '@testing-library/react';
import { expect, it, vi } from 'vitest';
import * as client from './client';
import { SimContext } from '../sim/sim';
import { testSim } from '../testing/testSim';
import { StoredSessionView } from './StoredSessionView';

const sim = testSim({
  lapChart: { channels: ['speed'], component: () => <div>Telemetry chart</div> },
});

it('shows the chart after retrying a failed lap selection', async () => {
  const fetchLap = vi
    .spyOn(client, 'fetchLapTelemetry')
    .mockRejectedValueOnce(new Error('Invalid response'))
    .mockResolvedValueOnce({ lapNumber: 2, samples: [] })
    .mockResolvedValueOnce({ lapNumber: 1, samples: [] });

  try {
    render(
      <SimContext value={sim}>
        <StoredSessionView
          session={{
            sessionId: 'abc',
            startedAtUtc: '2026-01-01T00:00:00Z',
            sessionType: 1,
            driverMismatch: false,
            lapCount: 2,
            sampleCount: 2,
          }}
          laps={[]}
          sampledLapNumbers={[1, 2]}
        />
      </SimContext>,
    );

    await screen.findByText('Could not load lap 1');
    fireEvent.click(screen.getByText('Lap 2'));
    await screen.findByText('Telemetry chart');
    fireEvent.click(screen.getByText('Lap 1'));
    await screen.findByText('Telemetry chart');
    expect(screen.queryByText('Could not load lap 1')).toBeNull();
  } finally {
    fetchLap.mockRestore();
  }
});
