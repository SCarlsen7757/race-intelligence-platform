import type { StoredLap, StoredTrend } from '@race-intelligence/shared/history/contracts.ts';
import { median } from '@race-intelligence/shared/race/median.ts';
import type { OperatingWindowRow } from '../telemetry/contracts';
import {
  CarHistory,
  CHANNELS,
  HIGHEST,
  ENOUGH_OF_LAP,
  lastKnown,
  type CarSamples,
} from './CarHistory';

/** What to ask the read service for, to have the same history as on the live screens. */
export const TREND_CHANNELS: readonly string[] = [
  'trackPositionFraction',
  ...CHANNELS.filter((name) => !HIGHEST.includes(name)),
];

/** The history of the car, as if somebody had followed it through the whole session. */
export function samplesOf({ lapNumbers, channels }: StoredTrend): CarSamples {
  const car = new CarHistory();
  const names = Object.keys(channels);
  lapNumbers.forEach((lapNumber, i) =>
    car.push({
      capturedAtUtc: String(i),
      sample: {
        ...Object.fromEntries(names.map((name) => [name, channels[name]![i]])),
        lapNumber,
      },
    }),
  );

  return car.samples;
}

/** How it was at the end of a lap. */
export function upTo(samples: CarSamples, lap: number): CarSamples {
  const last = samples.laps.findLastIndex((at) => Math.floor(at) <= lap);
  const count = last < 0 ? samples.count : last + 1;

  return { ...samples, count, services: samples.services.filter((at) => at < count) };
}

/** The working ranges of the tyres that were on. */
export function windowsOn(
  windows: readonly OperatingWindowRow[],
  now: CarSamples,
): readonly OperatingWindowRow[] {
  const [front, rear] = (['tyreSubtypeFront', 'tyreSubtypeRear'] as const).map((name) =>
    lastKnown(now.channels[name], now.count),
  );

  return windows.filter(({ corner, compound = Number.NaN }) =>
    Object.is(compound, corner < 2 ? front : rear),
  );
}

/** What every whole lap took from the tank. One on which the car was filled up is left out. */
export function fuelByLap(samples: CarSamples): ReadonlyMap<number, number> {
  const { laps, count, channels, services } = samples;
  const filled = services.map((at) => Math.floor(laps[at]!));
  const used = new Map<number, number>();
  let before = channels.fuelLeft[0]!;

  // The last sample of each lap is as near the line as the first of the next.
  for (let i = 0; i < count - 1; i++) {
    const lap = Math.floor(laps[i]!);
    if (Math.floor(laps[i + 1]!) === lap) {
      continue;
    }

    const left = channels.fuelLeft[i]!;
    // Zero is a session that does not use any fuel.
    if (before > left && !filled.includes(lap)) {
      used.set(lap, before - left);
    }
    before = left;
  }

  return used;
}

/** What was driven on one set of tyres, or one tank. */
export interface CarStint {
  readonly from: number;
  readonly to: number;
  /** The middle lap time, without the laps from the grid, into the pits and out of them. */
  readonly paceMs: number | null;
  /** What a lap took, on average. */
  readonly fuelPerLap: number | null;
  /** The same for each tyre, as a share of a new one. */
  readonly wearPerLap: readonly (number | null)[];
  /** The middle of the tread of each tyre. */
  readonly temperature: readonly (number | null)[];
}

const WHEELS = ['Fl', 'Fr', 'Rl', 'Rr'] as const;
/** What less than this has used says too little. */
const LEAST_LAPS = 0.5;

/** The stints, which are not stored. A new one begins where the tyres are new or there is more fuel. */
export function stintsOf(samples: CarSamples, laps: readonly StoredLap[]): readonly CarStint[] {
  const { count, channels, services } = samples;
  const starts = [0, ...services];
  const lapOf = (at: number) => samples.laps[at]!;
  // The box can be on either side of the line.
  const firstLap = (i: number) => (i === 0 ? Math.floor(lapOf(0)) : Math.round(lapOf(starts[i]!)));

  return starts.flatMap((start, i) => {
    const isLast = i === starts.length - 1;
    const end = isLast ? count : starts[i + 1]!;
    const from = firstLap(i);
    const to = isLast
      ? Math.max(from, Math.floor(lapOf(count - 1) - ENOUGH_OF_LAP))
      : firstLap(i + 1) - 1;
    if (end <= start || to < from) {
      return [];
    }

    const within = (values: readonly number[]) =>
      values.slice(start, end).filter((value) => !Number.isNaN(value));
    const driven = lapOf(end - 1) - lapOf(start);
    const perLap = (values: readonly number[]) => {
      const known = within(values);
      return known.length === 0 || driven < LEAST_LAPS
        ? null
        : (known.at(-1)! - known[0]!) / driven;
    };
    const used = perLap(channels.fuelLeft);
    const paces = laps.flatMap(({ lapNumber, lapTimeMs }) =>
      lapTimeMs !== undefined &&
      lapNumber > (i === 0 ? Math.max(from - 1, 1) : from) &&
      lapNumber <= (isLast ? to : to - 1)
        ? [lapTimeMs]
        : [],
    );

    return [
      {
        from,
        to,
        paceMs: median(paces),
        fuelPerLap: used && -used,
        wearPerLap: WHEELS.map((wheel) => perLap(channels[`tyreWear${wheel}`])),
        temperature: WHEELS.map((wheel) => {
          const known = within(channels[`tyreTemp${wheel}Middle`]);
          return known.length === 0
            ? null
            : known.reduce((sum, value) => sum + value, 0) / known.length;
        }),
      },
    ];
  });
}
