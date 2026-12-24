import { createContext, useContext, type ReactNode } from 'react';
import { useRaceSession } from '@race-intelligence/shared/race/session.ts';
import type { OperatingWindowRow } from '../telemetry/contracts';
import { useCar, useLapSummaries, useSlowFrame } from '../telemetry/hooks';
import type { CarSamples } from './CarHistory';
import { modelFrom } from './fuel';
import { finishLap } from './trends';

/** The car as its charts see it, on the live screens and in a stored session. */
export interface CarView {
  readonly samples: CarSamples;
  /** Up to the moment that the numbers are about. The lines have all of it. */
  readonly now: CarSamples;
  readonly windows: readonly OperatingWindowRow[] | undefined;
  /** The lap number at which the driver's race ends, when that is still to come. */
  readonly finish: number | null;
  readonly burnPerLap: number | null;
  /** The lap that was chosen in a stored session. */
  readonly lap?: number;
  readonly onLap?: (lap: number) => void;
}

const CarViewContext = createContext<CarView | null>(null);

export const CarViewProvider = CarViewContext.Provider;

export function useCarView(): CarView {
  const view = useContext(CarViewContext);
  if (view === null) {
    throw new Error('useCarView must be used inside a CarViewProvider.');
  }

  return view;
}

/** The car that is followed, as it is just now. */
export function LiveCar({ children }: { children: ReactNode }) {
  const { selected, lapsToGo } = useRaceSession();
  const samples = useCar(selected);
  const windows = useSlowFrame(selected)?.message.operatingWindows;
  // The same use as in the key figures, so that the two never disagree.
  const { burnPerLap } = modelFrom(useLapSummaries(selected));

  return (
    <CarViewContext
      value={{ samples, now: samples, windows, finish: finishLap(samples, lapsToGo), burnPerLap }}
    >
      {children}
    </CarViewContext>
  );
}
