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
  return Float64Array.from({ length: sampleCount }, (_, i) => {
    const value = values?.[i];
    return typeof value === 'number' || typeof value === 'boolean'
      ? Number(value) * scale
      : Number.NaN;
  });
}
