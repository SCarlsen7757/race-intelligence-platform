import { turnAt } from '@race-intelligence/shared/compare/circuit.ts';
import type { CircuitMap, Outline } from '@race-intelligence/shared/compare/simLaps.ts';
import { getJson } from '@race-intelligence/shared/history/client.ts';
import type { DrivenLap } from '../telemetry/contracts';
import { positionTime } from '../telemetry/positionClock';
import { column } from './column';

/** Bends are measured over this many places to each side. */
const REACH = 5;

/**
 * RaceRoom's x and z are level with the ground, and y is up.
 *
 * Its documentation does not say whether they make a circuit seen from above or from below, which turns
 * every corner the other way. The driver knows: steering is above zero to the right.
 */
function outlineOf(
  x: ArrayLike<number>,
  z: ArrayLike<number>,
  steering: ArrayLike<number>,
): Outline {
  const outline = { x: Float32Array.from(x), y: Float32Array.from(z) };
  let agreement = 0;
  for (let at = 0; at < steering.length; at++) {
    agreement -= (turnAt(outline, at, REACH) || 0) * (steering[at]! || 0);
  }

  return agreement < 0 ? { ...outline, x: outline.x.map((value) => -value) } : outline;
}

/** Where RaceRoom's circuits go, by the positions of the car. */
export const CIRCUIT_MAP: CircuitMap = {
  find: async (recordingId, signal) =>
    (await getJson<{ lap?: DrivenLap }>(`/api/v1/recordings/${recordingId}/map-lap`, signal)).lap ??
    null,

  reader: {
    channels: [
      'simulationTime',
      'trackPositionFraction',
      'worldPositionX',
      'worldPositionZ',
      'steering',
    ],
    read: (columns, count) => ({
      time: column(columns, 'simulationTime', count).map(positionTime),
      fraction: column(columns, 'trackPositionFraction', count),
      lines: {
        x: column(columns, 'worldPositionX', count),
        z: column(columns, 'worldPositionZ', count),
        steering: column(columns, 'steering', count),
      },
      steps: {},
    }),
  },

  outline: ({ values }) => outlineOf(values.x!, values.z!, values.steering!),

  colours: [
    { id: 'speed', name: 'Speed', rows: ['speed'] },
    { id: 'pedals', name: 'Pedals', rows: ['brake', 'throttle'] },
    { id: 'gear', name: 'Gear', rows: ['gear'] },
  ],
};
