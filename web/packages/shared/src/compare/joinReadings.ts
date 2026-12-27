import type { IsMoment, LapReading } from './simLaps';

/** The samples of one lap, or of several one after the other. */
export interface Reading extends Pick<LapReading, 'lines' | 'steps' | 'calculated'> {
  /** Not one that belongs to the lap beside it. */
  readonly isInLap: IsMoment;
  /** Also in the part and at the moments that were chosen. */
  readonly isCounted: IsMoment;
}

type Series = LapReading['lines'];

function join(counts: readonly number[], all: readonly Series[]): Series {
  const length = counts.reduce((sum, count) => sum + count, 0);
  const keys = new Set(all.flatMap((series) => Object.keys(series)));

  return Object.fromEntries(
    [...keys].map((key) => {
      const values = new Float64Array(length).fill(Number.NaN);
      let start = 0;
      all.forEach((series, i) => {
        values.set(series[key] ?? [], start);
        start += counts[i]!;
      });
      return [key, values];
    }),
  );
}

/** Several laps as one. Each has to be read by itself first, because it has an end and a beginning. */
export function joinReadings(
  laps: readonly { readonly count: number; readonly reading: Reading }[],
): Reading {
  if (laps.length === 1) {
    return laps[0]!.reading;
  }

  const counts = laps.map(({ count }) => count);
  const flags = (kind: 'isInLap' | 'isCounted'): IsMoment => {
    const met = laps.flatMap(({ count, reading }) =>
      Array.from({ length: count }, (_, at) => reading[kind](at)),
    );
    return (at) => met[at] === true;
  };

  return {
    lines: join(
      counts,
      laps.map(({ reading }) => reading.lines),
    ),
    steps: join(
      counts,
      laps.map(({ reading }) => reading.steps),
    ),
    calculated: [...new Set(laps.flatMap(({ reading }) => reading.calculated ?? []))],
    isInLap: flags('isInLap'),
    isCounted: flags('isCounted'),
  };
}
