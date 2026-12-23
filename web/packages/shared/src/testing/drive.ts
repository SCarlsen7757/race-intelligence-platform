import type { StoredLapSamples } from '../history/contracts';

/** One lap of a car at constant speed, that loses time in one place. */
export interface DrivenLap {
  /** Without any loss. */
  readonly seconds: number;
  /** Extra seconds, spread evenly between two lap fractions. */
  readonly loss?: { readonly from: number; readonly to: number; readonly seconds: number };
}

const SAMPLE_SECONDS = 0.02;

/** How far round the lap the car is, this many seconds into it. */
function placeAt({ seconds, loss }: DrivenLap, elapsed: number): number {
  if (loss === undefined) {
    return elapsed / seconds;
  }

  const enters = loss.from * seconds;
  const leaves = loss.to * seconds + loss.seconds;
  if (elapsed <= enters) {
    return elapsed / seconds;
  }

  return elapsed < leaves
    ? loss.from + ((elapsed - enters) / (leaves - enters)) * (loss.to - loss.from)
    : (elapsed - loss.seconds) / seconds;
}

export const durationOf = (lap: DrivenLap): number => lap.seconds + (lap.loss?.seconds ?? 0);

/** Laps driven one after the other, as the read service would send them. The first is lap 1. */
export function drive(
  laps: readonly DrivenLap[],
  channels: (time: number, place: number, lap: DrivenLap) => Record<string, number | boolean>,
): StoredLapSamples[] {
  let line = 100;

  return laps.map((lap, i) => {
    const end = line + durationOf(lap);
    const samples: Record<string, number | boolean>[] = [];
    // The clock does not start again on the line.
    for (let n = Math.ceil(line / SAMPLE_SECONDS); n * SAMPLE_SECONDS < end; n++) {
      const time = n * SAMPLE_SECONDS;
      samples.push(channels(time, placeAt(lap, time - line), lap));
    }

    line = end;

    return {
      lapNumber: i + 1,
      sampleCount: samples.length,
      channels: Object.fromEntries(
        Object.keys(samples[0]!).map((name) => [name, samples.map((sample) => sample[name]!)]),
      ),
    };
  });
}
