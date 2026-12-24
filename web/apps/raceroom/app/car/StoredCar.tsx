import {
  createContext,
  useContext,
  useEffect,
  useMemo,
  useState,
  type ComponentProps,
} from 'react';
import { fetchTrend, getJson } from '@race-intelligence/shared/history/client.ts';
import type { StoredLap } from '@race-intelligence/shared/history/contracts.ts';
import type { SimStored } from '@race-intelligence/shared/stored/simStored.ts';
import type { OperatingWindowRow } from '../telemetry/contracts';
import { HIGHEST, type CarSamples } from './CarHistory';
import { CarViewProvider, type CarView } from './carView';
import { samplesOf, TREND_CHANNELS, upTo, windowsOn } from './storedSamples';

interface Recording {
  readonly samples: CarSamples;
  readonly windows: readonly OperatingWindowRow[];
}

async function load(
  sessionId: string,
  known: readonly number[],
  signal: AbortSignal,
): Promise<Recording> {
  const [trend, windows] = await Promise.all([
    fetchTrend(sessionId, TREND_CHANNELS, HIGHEST, signal),
    getJson<OperatingWindowRow[]>(`/api/v1/sessions/${sessionId}/operating-windows`, signal),
  ]);

  return { samples: samplesOf(trend, known), windows };
}

const StoredLapsContext = createContext<readonly StoredLap[]>([]);

/** The laps that were finished. */
export const useStoredLaps = () => useContext(StoredLapsContext);

/** Loads the car of a stored session, for the charts in it. */
export function StoredCar({
  data: { session, laps, sampledLapNumbers },
  lap,
  onLap,
  children,
}: ComponentProps<SimStored['Frame']>) {
  const { sessionId } = session;
  const [recording, setRecording] = useState<Recording | 'failed' | null>(null);

  useEffect(() => {
    if (recording !== null) {
      return;
    }

    const controller = new AbortController();
    load(sessionId, sampledLapNumbers, controller.signal).then(setRecording, () => {
      if (!controller.signal.aborted) {
        setRecording('failed');
      }
    });

    return () => controller.abort();
  }, [sessionId, sampledLapNumbers, recording]);

  const view = useMemo((): CarView | null => {
    if (recording === null || recording === 'failed') {
      return null;
    }

    const now = upTo(recording.samples, lap);
    return {
      samples: recording.samples,
      now,
      windows: windowsOn(recording.windows, now),
      finish: null,
      burnPerLap: null,
      lap,
      onLap,
    };
  }, [recording, lap, onLap]);

  if (view === null) {
    return (
      <div className="race__state" role="status">
        {recording === 'failed' ? (
          <>
            <p>The car could not be loaded.</p>
            <button type="button" className="button" onClick={() => setRecording(null)}>
              Try again
            </button>
          </>
        ) : (
          <p>Loading…</p>
        )}
      </div>
    );
  }

  return (
    <StoredLapsContext value={laps}>
      <CarViewProvider value={view}>{children}</CarViewProvider>
    </StoredLapsContext>
  );
}
