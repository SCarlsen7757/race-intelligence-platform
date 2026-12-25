import type { StoredLapSamples } from '../history/contracts';
import { insideOf } from './histogram';
import type { Distribution, Relation, SimLaps, TraceReader, TraceRow, TraceSet } from './simLaps';
import { placeUnit, placeValue, type Track } from './track';

type CsvColumn = Pick<TraceRow, 'key' | 'name' | 'unit'>;

/** What to write of each lap. */
export interface CsvContent {
  readonly columns: readonly CsvColumn[];
  /** A column is read by the first of them that has it. */
  readonly readers: readonly TraceReader[];
}

export interface CsvLap {
  /** Laps with the same number are told apart by the session and the driver. */
  readonly sessionStart: string;
  readonly driver: string;
  /** The simulator's, because names change and two drivers can have the same one. */
  readonly simDriverId: string;
  readonly samples: StoredLapSamples;
}

/** The rows of a set of traces. */
export const contentOfSet = (laps: SimLaps, { rows, reader }: TraceSet): CsvContent => ({
  columns: rows,
  readers: reader === null ? [laps] : [reader, laps],
});

/** Everything that these charts are drawn from. */
export function contentOfCharts(
  distributions: readonly Distribution[],
  relations: readonly Relation[],
): CsvContent {
  const axes = relations.flatMap(({ x, y, plots }) =>
    [
      { axis: x, side: 'x' as const },
      { axis: y, side: 'y' as const },
    ].flatMap(({ axis, side }) =>
      plots.map((plot) => ({
        key: plot[side],
        // The same series in every plot is not one for each wheel.
        name: plots.some((other) => other[side] !== plot[side])
          ? `${axis.name} ${plot.name}`
          : axis.name,
        unit: axis.unit,
      })),
    ),
  );
  const columns = new Map<string, CsvColumn>();
  for (const column of [...distributions.flatMap(({ rows }) => rows), ...axes]) {
    if (!columns.has(column.key)) {
      columns.set(column.key, column);
    }
  }

  return {
    columns: [...columns.values()],
    readers: [...distributions, ...relations].map(({ reader }) => reader),
  };
}

export const channelsOf = ({ readers }: CsvContent): readonly string[] => [
  ...new Set(readers.flatMap(({ channels }) => channels)),
];

/** Telemetry has no more digits than this, and the rest is only noise from converting units. */
const DIGITS = 7;

const written = (value: number | undefined): string =>
  value === undefined || !Number.isFinite(value) ? '' : String(Number(value.toPrecision(DIGITS)));

const quoted = (text: string) => (/[",\r\n]/.test(text) ? `"${text.replaceAll('"', '""')}"` : text);

/** What somebody else chose, such as a name. A spreadsheet would run one that begins like a formula. */
const textOnly = (text: string) => quoted(/^[=+\-@\t\r]/.test(text) ? `'${text}` : text);

/** One line for every sample as it was recorded, one lap after the other. */
export function lapsCsv(
  track: Track,
  { columns, readers }: CsvContent,
  laps: readonly CsvLap[],
): string {
  const read = laps.map(({ samples, ...of }) => {
    const readings = readers.map((reader) => reader.read(samples.channels, samples.sampleCount));
    const found = columns.map(({ key }) => {
      const reading = readings.find(({ lines, steps }) => key in lines || key in steps);
      return {
        values: reading?.recorded?.[key] ?? reading?.lines[key] ?? reading?.steps[key] ?? [],
        isCalculated: reading?.calculated?.includes(key) ?? false,
      };
    });

    return { ...of, samples, found, reading: readings[0]! };
  });

  const head = [
    'Session',
    'Driver',
    'Driver ID',
    'Lap',
    'Time (s)',
    `Place (${placeUnit(track)})`,
    ...columns.map(({ name, unit }, i) => {
      const calculated = read.some(({ found }) => found[i]!.isCalculated) ? 'calculated' : '';
      const about = [unit, calculated].filter((part) => part !== '').join(', ');
      return about === '' ? name : `${name} (${about})`;
    }),
  ];

  const lines = read.flatMap(({ sessionStart, driver, simDriverId, samples, found, reading }) => {
    const { fraction, time: positionTime, recorded: { time = positionTime } = {} } = reading;
    const isInside = insideOf({ fraction }, null);
    const every = Array.from({ length: samples.sampleCount }, (_, at) => at);
    const isUnknown = (at: number) => !Number.isFinite(fraction[at] ?? Number.NaN);
    let first = every.findIndex(isInside);
    let last = every.findLastIndex(isInside);
    // Where the car was can be unknown at the ends, and the rest of the sample is still from this lap.
    while (first > 0 && isUnknown(first - 1)) {
      first--;
    }
    while (last < every.length - 1 && isUnknown(last + 1)) {
      last++;
    }
    const inLap = every.slice(first, last + 1);
    const start = time[inLap[0] ?? 0] ?? Number.NaN;
    const name = textOnly(driver);
    const id = textOnly(simDriverId);

    return inLap.map((at) =>
      [
        sessionStart,
        name,
        id,
        samples.lapNumber,
        written(time[at]! - start),
        written(placeValue(track, fraction[at]! * track.end)),
        ...found.map(({ values }) => written(values[at])),
      ].join(','),
    );
  });

  return [head.map(quoted).join(','), ...lines, ''].join('\r\n');
}
