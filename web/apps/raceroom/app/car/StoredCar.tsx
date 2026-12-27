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
import { FULL_THROTTLE, PRESSED } from '../laps/conditions';
import type { LapDriving, OperatingWindowRow } from '../telemetry/contracts';
import { HIGHEST, type CarSamples } from './CarHistory';
import { CarViewProvider, type CarView } from './carView';
import { samplesOf, TREND_CHANNELS, upTo, windowsOf, windowsOn } from './storedSamples';

interface Driven {
  readonly samples: CarSamples;
  readonly windows: readonly OperatingWindowRow[];
  /** What the driver did on every lap, in order. */
  readonly driving: readonly LapDriving[];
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
        const [trend, windows, driving] = await Promise.all([
          fetchTrend(recordingId, TREND_CHANNELS, HIGHEST, signal),
          getJson<OperatingWindowRow[]>(
            `api/v1/recordings/${recordingId}/operating-windows`,
            signal,
          ),
          getJson<LapDriving[]>(
            `api/v1/recordings/${recordingId}/pedals-and-gears?pressed=${PRESSED}&full=${FULL_THROTTLE}`,
            signal,
          ),
        ]);
        const known = new Set(
          sampledLapNumbers.filter((lap) => recordingOf.get(lap) === recording),
        );
        return {
          trend,
          windows,
          known,
          driving: driving.filter((lap) => known.has(lap.lapNumber)),
        };
      }),
  );

  return {
    samples: samplesOf(loaded),
    windows: windowsOf(loaded.map(({ windows }) => windows)),
    driving: loaded.flatMap(({ driving }) => driving).toSorted((a, b) => a.lapNumber - b.lapNumber),
  };
}

const StoredLapsContext = createContext<readonly StoredLap[]>([]);

/** The laps that were finished. */
export const useStoredLaps = () => useContext(StoredLapsContext);

const DrivingContext = createContext<readonly LapDriving[]>([]);

/** What the driver did on every lap with telemetry. */
export const useDriving = () => useContext(DrivingContext);

interface StoredSettings {
  /** What the charts have in the address. */
  readonly settings: string | undefined;
  readonly onSettings: (settings: string | undefined) => void;
}

const SettingsContext = createContext<StoredSettings>({ settings: undefined, onSettings() {} });

export const useStoredSettings = () => useContext(SettingsContext);

/** A car that nothing is known of yet. */
const UNKNOWN: Driven = { samples: samplesOf([]), windows: [], driving: [] };

/** Loads the car of a driver in a stored session, for the charts of it. */
export function StoredCar({
  data,
  lap,
  onLap,
  settings,
  onSettings,
  needed,
  children,
}: ComponentProps<SimStored['Frame']>) {
  // Whose it is, because the page can go on to another driver while this is on screen.
  const [answer, setAnswer] = useState<{ of: object; is: Driven | 'failed' } | null>(null);
  const car = cars.get(data) ?? (answer?.of === data ? answer.is : null);

  const isWanted = needed && lap !== null && car === null;
  useEffect(() => {
    if (!isWanted) {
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
  }, [data, isWanted]);

  const { samples, windows, driving } = car === null || car === 'failed' ? UNKNOWN : car;
  const view = useMemo((): CarView => {
    const now = lap === null ? samples : upTo(samples, lap);
    return {
      samples,
      now,
      windows: windowsOn(windows, now),
      finish: null,
      burnPerLap: null,
      ...(lap !== null && { lap }),
      onLap,
    };
  }, [samples, windows, lap, onLap]);

  const chosen = useMemo(() => ({ settings, onSettings }), [settings, onSettings]);

  return (
    <StoredLapsContext value={data.laps}>
      <DrivingContext value={driving}>
        <SettingsContext value={chosen}>
          <CarViewProvider value={view}>
            {children(
              car === 'failed'
                ? { reason: 'The car could not be loaded.', retry: () => setAnswer(null) }
                : car === null && needed
                  ? { reason: 'Loading…' }
                  : null,
            )}
          </CarViewProvider>
        </SettingsContext>
      </DrivingContext>
    </StoredLapsContext>
  );
}
