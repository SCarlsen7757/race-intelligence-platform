import type { LapColumns } from '@race-intelligence/shared/compare/simLaps.ts';
import type { RaceRoomSample } from '../telemetry/channels.gen';

/** One channel as numbers, times a factor, with NaN where nothing was recorded. */
export function column(
  columns: LapColumns,
  name: keyof RaceRoomSample,
  sampleCount: number,
  scale = 1,
) {
  const values = columns[name];
  const numbers = new Float64Array(sampleCount);
  // Not Float64Array.from, which is many times slower. The lap being driven is read ten times a second.
  for (let i = 0; i < sampleCount; i++) {
    const value = values?.[i];
    numbers[i] =
      typeof value === 'number' || typeof value === 'boolean' ? Number(value) * scale : Number.NaN;
  }

  return numbers;
}
