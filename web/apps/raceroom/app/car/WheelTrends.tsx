import { useMemo, type ReactNode } from 'react';
import { NOT_REPORTED } from '@race-intelligence/shared/format/format.ts';
import type { TrendLine } from '@race-intelligence/shared/race/drawTrend.ts';
import { TrendCanvas } from '@race-intelligence/shared/race/TrendCanvas.tsx';
import type { OperatingWindow, OperatingWindowRow } from '../telemetry/contracts';
import { WHEELS } from '../telemetry/contracts';
import { CORNERS, type CarSamples, type Corner } from './CarHistory';
import { useCarView } from './carView';
import { rangeOf, viewOf, type Scale } from './trends';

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
  /** The lap that was chosen in a stored session. */
  readonly lap?: number;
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
  const { samples, now, windows, finish, lap, onLap } = useCarView();

  const wheels = useMemo(() => {
    const read = CORNERS.map((corner, wheel) =>
      chart.read(corner, wheel, {
        samples,
        windows,
        finish,
        ...(lap !== undefined && { lap }),
      }),
    );
    const known = read.filter((wheel) => wheel !== null);
    if (known.length === 0) {
      return null;
    }

    const range = rangeOf(
      known.flatMap(({ line, spread }) => [line, ...(spread ?? [])]),
      chart.scale,
      known.flatMap(({ window, expected }) => [window?.cold, window?.hot, expected?.value]),
    );
    const view = viewOf(samples, chart.toFinish === true ? finish : null);
    const stops = samples.services.map((at) => samples.laps[at]!);

    return read.map(
      (wheel, i) =>
        wheel && {
          ...wheel,
          drawing: {
            line: wheel.line,
            ...(wheel.spread && { spread: wheel.spread }),
            view,
            range,
            band: bandOf(wheel.window),
            stops,
            expected: wheel.expected ?? null,
            ...(chart.scale.label && { label: chart.scale.label }),
            named: i >= 2,
            ...(lap !== undefined && { chosen: lap }),
          },
        },
    );
  }, [chart, samples, windows, finish, lap]);

  const numbers = useMemo(
    () =>
      CORNERS.map((corner, wheel) =>
        chart.read(corner, wheel, {
          samples: now,
          windows,
          finish,
          ...(lap !== undefined && { lap }),
        }),
      ),
    [chart, now, windows, finish, lap],
  );

  if (samples.count === 0 || wheels === null) {
    return <Missing name={chart.name} />;
  }

  return (
    <div className="car-chart fits">
      <h2>
        {chart.name} <small>{chart.unit}</small>
      </h2>
      <div className="wheels">
        {wheels.map((wheel, i) => (
          <div key={WHEELS[i]} role="group" aria-label={WHEELS[i]}>
            <p>
              <span>{WHEELS[i]}</span>
              {wheel === null ? (
                <small>{lap === undefined ? 'Not reported' : 'Not recorded'}</small>
              ) : (
                <>
                  <b>{numbers[i]?.now ?? NOT_REPORTED}</b>
                  {numbers[i]?.state != null && <mark>{numbers[i].state}</mark>}
                  {numbers[i]?.detail != null && <small>{numbers[i].detail}</small>}
                </>
              )}
            </p>
            {wheel !== null && <TrendCanvas drawing={wheel.drawing} onLap={onLap} />}
          </div>
        ))}
      </div>
    </div>
  );
}

/** Says why there is no chart. */
export function Missing({ name }: { name: string }) {
  const { samples, lap } = useCarView();
  return (
    <p className="pane__missing">
      <b>{name}</b>{' '}
      {lap !== undefined
        ? 'Not recorded'
        : samples.count === 0
          ? 'No telemetry yet'
          : 'Not reported by this car'}
    </p>
  );
}

function bandOf(window: OperatingWindow | undefined): readonly [number, number] | null {
  const { cold, hot } = window ?? {};
  return cold == null && hot == null ? null : [cold ?? -Infinity, hot ?? Infinity];
}
