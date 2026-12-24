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

/**
 * What has been loaded, for as long as the page has the session. Another visit to the tab needs nothing
 * new, and opening the page again loads the session again, and with it this.
 */
const recordings = new WeakMap<object, Recording>();

async function load(
  recordingId: string,
  known: readonly number[],
  signal: AbortSignal,
): Promise<Recording> {
  const [trend, windows] = await Promise.all([
    fetchTrend(recordingId, TREND_CHANNELS, HIGHEST, signal),
    getJson<OperatingWindowRow[]>(`/api/v1/recordings/${recordingId}/operating-windows`, signal),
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
  const { recordingId } = session;
  // Of which session it is, because the page can load that again while this is on screen.
  const [answer, setAnswer] = useState<{ of: object; is: Recording | 'failed' } | null>(null);
  const recording = recordings.get(session) ?? (answer?.of === session ? answer.is : null);

  useEffect(() => {
    if (recording !== null) {
      return;
    }

    const controller = new AbortController();
    load(recordingId, sampledLapNumbers, controller.signal).then(
      (loaded) => {
        recordings.set(session, loaded);
        setAnswer({ of: session, is: loaded });
      },
      () => {
        if (!controller.signal.aborted) {
          setAnswer({ of: session, is: 'failed' });
        }
      },
    );

    return () => controller.abort();
  }, [session, recordingId, sampledLapNumbers, recording]);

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
            <button type="button" className="button" onClick={() => setAnswer(null)}>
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
