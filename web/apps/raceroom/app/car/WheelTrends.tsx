import { useMemo, type ReactNode } from 'react';
import type { TrendLine } from '@race-intelligence/shared/race/drawTrend.ts';
import { useRaceSession } from '@race-intelligence/shared/race/session.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import type { OperatingWindow, OperatingWindowRow } from '../telemetry/contracts';
import { WHEELS } from '../telemetry/contracts';
import { useCar, useSlowFrame } from '../telemetry/hooks';
import { CORNERS, type CarSamples, type Corner } from './CarHistory';
import { finishLap, rangeOf, type Scale } from './trends';

/** One wheel of a chart. */
export interface WheelTrend {
  /** What it is now. */
  readonly now: ReactNode;
  /** A word for what is out of the ordinary. */
  readonly state?: string | null;
  readonly detail?: string | null;
  readonly line: TrendLine;
  readonly spread?: readonly [TrendLine, TrendLine];
  readonly window?: OperatingWindow;
  readonly expected?: { readonly lap: number; readonly value: number } | null;
}

export interface WheelContext {
  readonly samples: CarSamples;
  readonly windows: readonly OperatingWindowRow[] | undefined;
  /** The lap number at which the driver's race ends. */
  readonly finish: number | null;
}

/** A chart of the four wheels. */
export interface WheelChart {
  readonly name: string;
  readonly unit: string;
  readonly scale: Scale;
  /** Null when the car does not report it. */
  readonly read: (corner: Corner, wheel: number, context: WheelContext) => WheelTrend | null;
  /** Whether the time axis goes on to the end of the race. */
  readonly toFinish?: boolean;
}

/** One channel for each wheel, where the wheels are on the car, all to the same scale. */
export function WheelTrends({ chart }: { chart: WheelChart }) {
  const { selected, lapsToGo } = useRaceSession();
  const samples = useCar(selected);
  const windows = useSlowFrame(selected)?.message.operatingWindows;
  const finish = finishLap(samples, lapsToGo);

  const wheels = useMemo(() => {
    const read = CORNERS.map((corner, wheel) =>
      chart.read(corner, wheel, { samples, windows, finish }),
    );
    const known = read.filter((wheel) => wheel !== null);
    if (known.length === 0) {
      return null;
    }

    const range = rangeOf(
      known.flatMap(({ line, spread }) => [line, ...(spread ?? [])]),
      samples.count,
      chart.scale,
      known.flatMap(({ window, expected }) => [window?.cold, window?.hot, expected?.value]),
    );
    const from = samples.laps[0]!;
    const now = samples.laps[samples.count - 1]!;
    const view = [
      from,
      Math.max(from + 1, now, chart.toFinish === true && finish !== null ? finish : 0),
    ] as const;
    const stops = samples.services.map((at) => samples.laps[at]!);

    return read.map(
      (wheel, i) =>
        wheel && {
          ...wheel,
          drawing: {
            line: wheel.line,
            ...(wheel.spread && { spread: wheel.spread }),
            count: samples.count,
            view,
            range,
            band: bandOf(wheel.window),
            stops,
            expected: wheel.expected ?? null,
            ...(chart.scale.label && { label: chart.scale.label }),
            named: i >= 2,
          },
        },
    );
  }, [chart, samples, windows, finish]);

  if (samples.count === 0 || wheels === null) {
    return <Missing name={chart.name} samples={samples} />;
  }

  return (
    <div className="car-chart">
      <h2>
        {chart.name} <small>{chart.unit}</small>
      </h2>
      <div className="wheels">
        {wheels.map((wheel, i) => (
          <section key={WHEELS[i]} aria-label={WHEELS[i]}>
            <p>
              <span>{WHEELS[i]}</span>
              {wheel === null ? (
                <small>Not reported</small>
              ) : (
                <>
                  <b>{wheel.now}</b>
                  {wheel.state != null && <mark>{wheel.state}</mark>}
                  {wheel.detail != null && <small>{wheel.detail}</small>}
                </>
              )}
            </p>
            {wheel !== null && <TrendCanvas drawing={wheel.drawing} />}
          </section>
        ))}
      </div>
    </div>
  );
}

/** Says why there is no chart. */
export function Missing({ name, samples }: { name: string; samples: CarSamples }) {
  return (
    <p className="pane__missing">
      <b>{name}</b> {samples.count === 0 ? 'No telemetry yet' : 'Not reported by this car'}
    </p>
  );
}

function bandOf(window: OperatingWindow | undefined): readonly [number, number] | null {
  const { cold, hot } = window ?? {};
  return cold == null && hot == null ? null : [cold ?? -Infinity, hot ?? Infinity];
}
