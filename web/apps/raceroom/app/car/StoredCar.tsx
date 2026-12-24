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
import type { StoredSessionData } from '@race-intelligence/shared/compare/storedSession.ts';
import type { SimStored } from '@race-intelligence/shared/stored/simStored.ts';
import type { OperatingWindowRow } from '../telemetry/contracts';
import { HIGHEST, type CarSamples } from './CarHistory';
import { CarViewProvider, type CarView } from './carView';
import { samplesOf, TREND_CHANNELS, upTo, windowsOf, windowsOn } from './storedSamples';

interface Driven {
  readonly samples: CarSamples;
  readonly windows: readonly OperatingWindowRow[];
}

/**
 * What has been loaded, for as long as the page has the driver. Another visit to the tab needs nothing
 * new, and opening the page again loads the session again, and with it this.
 */
const cars = new WeakMap<StoredSessionData, Driven>();

async function load(
  { parts, recordingOf }: StoredSessionData,
  signal: AbortSignal,
): Promise<Driven> {
  const loaded = await Promise.all(
    parts
      // One without telemetry has no history to ask for.
      .filter(({ sampledLapNumbers }) => sampledLapNumbers.length > 0)
      .map(async ({ recording, sampledLapNumbers }) => {
        const { recordingId } = recording;
        const [trend, windows] = await Promise.all([
          fetchTrend(recordingId, TREND_CHANNELS, HIGHEST, signal),
          getJson<OperatingWindowRow[]>(
            `/api/v1/recordings/${recordingId}/operating-windows`,
            signal,
          ),
        ]);
        const known = sampledLapNumbers.filter((lap) => recordingOf.get(lap) === recording);
        return { trend, windows, known: new Set(known) };
      }),
  );

  return { samples: samplesOf(loaded), windows: windowsOf(loaded.map(({ windows }) => windows)) };
}

const StoredLapsContext = createContext<readonly StoredLap[]>([]);

/** The laps that were finished. */
export const useStoredLaps = () => useContext(StoredLapsContext);

/** Loads the car of a driver in a stored session, for the charts in it. */
export function StoredCar({ data, lap, onLap, children }: ComponentProps<SimStored['Frame']>) {
  // Whose it is, because the page can go on to another driver while this is on screen.
  const [answer, setAnswer] = useState<{ of: object; is: Driven | 'failed' } | null>(null);
  const car = cars.get(data) ?? (answer?.of === data ? answer.is : null);

  useEffect(() => {
    if (car !== null) {
      return;
    }

    const controller = new AbortController();
    load(data, controller.signal).then(
      (loaded) => {
        cars.set(data, loaded);
        setAnswer({ of: data, is: loaded });
      },
      () => {
        if (!controller.signal.aborted) {
          setAnswer({ of: data, is: 'failed' });
        }
      },
    );

    return () => controller.abort();
  }, [data, car]);

  const view = useMemo((): CarView | null => {
    if (car === null || car === 'failed') {
      return null;
    }

    const now = upTo(car.samples, lap);
    return {
      samples: car.samples,
      now,
      windows: windowsOn(car.windows, now),
      finish: null,
      burnPerLap: null,
      lap,
      onLap,
    };
  }, [car, lap, onLap]);

  if (view === null) {
    return (
      <div className="race__state" role="status">
        {car === 'failed' ? (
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
    <StoredLapsContext value={data.laps}>
      <CarViewProvider value={view}>{children}</CarViewProvider>
    </StoredLapsContext>
  );
}
