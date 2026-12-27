import type { TraceRow, TraceSet } from '@race-intelligence/shared/compare/simLaps.ts';
import {
  brakeBalance,
  brakePressure,
  brakeTemperature,
  camber,
  downforce,
  forwardG,
  power,
  readerOf,
  rideHeight,
  roll,
  sidewaysG,
  slip,
  suspensionSpeed,
  suspensionTravel,
  torque,
  turbo,
  tyreGrip,
  tyreLoad,
  tyrePressure,
  tyreTemperature,
  yawRate,
  type Quantity,
} from './quantities';

/** Alone there is room for more. */
const WHEEL_HEIGHT_ALONE = 110;
const HEIGHT_ALONE = 220;
/** In a set the speed only tells where on the track it is. */
const SPEED_HEIGHT = 96;

/** The sets a race engineer can choose from, with the rows that every lap already has. */
export function traceSets(rows: readonly TraceRow[]): {
  readonly sets: readonly TraceSet[];
  readonly singles: readonly TraceSet[];
} {
  const base = (key: string) => rows.find((row) => row.key === key)!;
  const speed: TraceRow = { ...base('speed'), height: SPEED_HEIGHT };
  const set = (
    id: string,
    name: string,
    first: readonly TraceRow[],
    ...quantities: readonly Quantity[]
  ): TraceSet => ({
    id,
    name,
    rows: [...first, ...quantities.flatMap((quantity) => quantity.rows)],
    reader: quantities.length === 0 ? null : readerOf(quantities),
  });
  const alone = (quantity: Quantity): TraceSet => {
    const height = quantity.rows.length === 1 ? HEIGHT_ALONE : WHEEL_HEIGHT_ALONE;
    return {
      id: `only-${quantity.id}`,
      name: quantity.name,
      rows: quantity.rows.map((row) => ({ ...row, height })),
      reader: readerOf([quantity]),
    };
  };

  return {
    sets: [
      set('driving', 'Driving', ['speed', 'brake', 'throttle', 'steering', 'gear'].map(base)),
      set('braking', 'Braking', [speed, base('brake'), base('gear')], forwardG, brakeBalance),
      set('turning', 'Turning', [speed, base('steering')], sidewaysG, yawRate, roll),
      set(
        'engine',
        'Engine',
        [speed, base('throttle'), base('gear'), base('engineSpeed')],
        torque,
        power,
        turbo,
      ),
      set('tyres', 'Tyres', [speed], tyreTemperature, tyrePressure),
      set('brakes', 'Brakes', [speed, base('brake')], brakeTemperature, brakePressure),
      set('suspension', 'Suspension', [speed], suspensionTravel, suspensionSpeed),
      set('ride-height', 'Ride height', [speed], rideHeight, downforce),
      set('wheel-slip', 'Wheel slip', [speed, base('brake'), base('throttle')], slip),
    ],
    singles: [
      ...rows.map((row): TraceSet => ({
        id: `only-${row.key}`,
        name: row.name,
        rows: [{ ...row, height: HEIGHT_ALONE }],
        reader: null,
      })),
      ...[
        forwardG,
        brakeBalance,
        brakePressure,
        brakeTemperature,
        sidewaysG,
        yawRate,
        roll,
        camber,
        torque,
        power,
        turbo,
        tyreTemperature,
        tyrePressure,
        tyreGrip,
        tyreLoad,
        suspensionTravel,
        suspensionSpeed,
        rideHeight,
        downforce,
        slip,
      ].map(alone),
    ],
  };
}
