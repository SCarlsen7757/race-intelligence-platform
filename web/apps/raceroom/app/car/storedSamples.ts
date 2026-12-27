import type { StoredLap, StoredTrend } from '@race-intelligence/shared/history/contracts.ts';
import { median } from '@race-intelligence/shared/race/median.ts';
import type { OperatingWindowRow } from '../telemetry/contracts';
import {
  CarHistory,
  CHANNELS,
  ENOUGH_OF_LAP,
  HIGHEST,
  lastKnown,
  type CarSamples,
} from './CarHistory';

/** What to ask the read service for, to have the same history as on the live screens. */
export const TREND_CHANNELS: readonly string[] = [
  'trackPositionFraction',
  ...CHANNELS.filter((name) => !HIGHEST.includes(name)),
];

/**
 * The history of the car, as if somebody had followed it through the whole session.
 *
 * Only for the laps that the rest of the page knows of. A session that is still being recorded can have
 * more by now.
 */
export function samplesOf(
  /** One for each time the driver came back, with the laps to take from it. */
  parts: readonly { readonly trend: StoredTrend; readonly known: ReadonlySet<number> }[],
): CarSamples {
  const car = new CarHistory();
  parts.forEach(({ trend: { lapNumbers, channels }, known }, part) => {
    const names = Object.keys(channels);
    lapNumbers.forEach((lapNumber, i) => {
      if (known.has(lapNumber)) {
        car.push({
          capturedAtUtc: `${part} ${i}`,
          sample: {
            ...Object.fromEntries(names.map((name) => [name, channels[name]![i]])),
            lapNumber,
          },
        });
      }
    });
  });

  return car.samples;
}

/** Everything unknown, for a lap whose samples do not say where the car was. */
const unknown = (lap: number): CarSamples => ({
  count: 1,
  laps: [lap],
  channels: Object.fromEntries(
    CHANNELS.map((name) => [name, [Number.NaN]]),
  ) as object as CarSamples['channels'],
  services: [],
});

/** How it was at the end of a lap. */
export function upTo(samples: CarSamples, lap: number): CarSamples {
  const count = samples.laps.findLastIndex((at) => Math.floor(at) === lap) + 1;
  if (count === 0) {
    return unknown(lap);
  }

  return { ...samples, count, services: samples.services.filter((at) => at < count) };
}

const windowKey = ({ corner, compound }: OperatingWindowRow) => `${corner} ${compound}`;

/** The working ranges of all recordings, once each. */
export const windowsOf = (
  parts: readonly (readonly OperatingWindowRow[])[],
): readonly OperatingWindowRow[] => [
  ...new Map(parts.flat().map((row) => [windowKey(row), row])).values(),
];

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

/** No further than this into its first lap, a recording has nearly all of it. */
const FROM_THE_LINE = 0.03;

/**
 * What every whole lap took from the tank. Only those that were seen from line to line, and on which
 * the car was not filled up.
 */
export function fuelByLap({ laps, count, channels }: CarSamples): ReadonlyMap<number, number> {
  const fuel = channels.fuelLeft;
  const used = new Map<number, number>();
  /** What was left at the start line of the lap. */
  let before = count > 0 && laps[0]! % 1 < FROM_THE_LINE ? fuel[0]! : Number.NaN;

  for (let i = 0; i < count - 1; i++) {
    const [at, next] = [laps[i]!, laps[i + 1]!];
    const [left, after] = [fuel[i]!, fuel[i + 1]!];
    // However little at a time, it never gets more on the track.
    if (after > left) {
      before = Number.NaN;
    }

    const lap = Math.floor(at);
    const line = Math.floor(next);
    if (line === lap) {
      continue;
    }

    const isBeside = line === lap + 1 && next - at < ENOUGH_OF_LAP && after <= left;
    const atLine = isBeside ? left + ((after - left) * (line - at)) / (next - at) : Number.NaN;
    // Zero is a session that does not use any fuel.
    if (before > atLine) {
      used.set(lap, before - atLine);
    }
    before = atLine;
  }

  return used;
}

/** What was driven on one set of tyres, or one tank. */
export interface CarStint {
  readonly from: number;
  readonly to: number;
  /** Those with a time, without the laps from the grid, into the pits and out of them. */
  readonly laps: readonly StoredLap[];
  /** The middle time of those laps. */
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
    const to = isLast ? Math.floor(lapOf(count - 1) - ENOUGH_OF_LAP) : firstLap(i + 1) - 1;
    if (end <= start || to < from) {
      return [];
    }

    const within = (values: readonly number[]) =>
      values.slice(start, end).filter((value) => !Number.isNaN(value));
    /** Over the part of the stint in which it was reported. */
    const perLap = (values: readonly number[]) => {
      const isReported = (value: number, at: number) =>
        at >= start && at < end && !Number.isNaN(value);
      const first = values.findIndex(isReported);
      const last = values.findLastIndex(isReported);
      const driven = first < 0 ? 0 : lapOf(last) - lapOf(first);
      return driven < LEAST_LAPS ? null : (values[last]! - values[first]!) / driven;
    };
    const used = perLap(channels.fuelLeft);
    const counted = laps.filter(
      ({ lapNumber, lapTimeMs }) =>
        lapTimeMs !== undefined &&
        lapNumber > (i === 0 ? Math.max(from - 1, 1) : from) &&
        lapNumber <= (isLast ? to : to - 1),
    );

    return [
      {
        from,
        to,
        laps: counted,
        paceMs: median(counted.map(({ lapTimeMs }) => lapTimeMs!)),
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
