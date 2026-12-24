import type {
  LapColumns,
  TraceReader,
  TraceRow,
  TraceSet,
} from '@race-intelligence/shared/compare/simLaps.ts';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import { WHEELS } from '../telemetry/contracts';
import { positionTime } from '../telemetry/positionClock';
import { column } from './column';

type ChannelName = keyof RaceRoomSample;

const GRAVITY = 9.81;
const DEGREES = 180 / Math.PI;
const WHEEL_HEIGHT = 56;
/** Alone there is room for more. */
const WHEEL_HEIGHT_ALONE = 110;
const HEIGHT_ALONE = 220;
/** In a set the speed only tells where on the track it is. */
const SPEED_HEIGHT = 96;

/** Slower than this, a small error in the speed is a large one in the slip. */
const SLOWEST_FOR_SLIP = 5;

/** A change is measured over this long to each side. The speed has too much noise for a shorter time. */
const G_SECONDS = 0.05;
/** Bumps are shorter than that, so only the samples on each side. */
const SUSPENSION_SECONDS = 0;
/** Samples further apart than this have nothing known between them. Ten a second are not. */
const LONGEST_STEP = 0.11;

/** Something that is recorded or worked out, in one row or in one for each wheel. */
interface Quantity {
  readonly id: string;
  /** What it is without a set around it to say so. */
  readonly name: string;
  readonly rows: readonly TraceRow[];
  readonly channels: readonly ChannelName[];
  /** One series for each row. */
  readonly read: (columns: LapColumns, count: number) => readonly Series[];
}

interface Series {
  readonly values: Float64Array;
  /** Not what the game reported. */
  readonly calculated?: boolean;
}

const isKnown = (values: Float64Array) => values.some((value) => !Number.isNaN(value));

/** How fast the values change, for each second. Nothing is known at the edges of a hole in the recording. */
export function slope(
  values: ArrayLike<number>,
  time: ArrayLike<number>,
  seconds: number,
): Float64Array {
  const joined = (i: number) => {
    const step = time[i + 1]! - time[i]!;
    return step > 0 && step <= LONGEST_STEP;
  };

  const beforeHole = (i: number) => time[i + 1]! - time[i]! > LONGEST_STEP;

  return Float64Array.from({ length: values.length }, (_, i) => {
    if (beforeHole(i - 1) || beforeHole(i)) {
      return Number.NaN;
    }

    let from = i;
    let to = i;
    while (from > 0 && joined(from - 1) && (from === i || time[i]! - time[from - 1]! <= seconds)) {
      from--;
    }
    while (
      to < values.length - 1 &&
      joined(to) &&
      (to === i || time[to + 1]! - time[i]! <= seconds)
    ) {
      to++;
    }

    return from === to ? Number.NaN : (values[to]! - values[from]!) / (time[to]! - time[from]!);
  });
}

/** What was recorded, or else what it can be worked out from. */
function recordedOr(recorded: Float64Array, calculate: () => Float64Array): Series {
  return isKnown(recorded) ? { values: recorded } : { values: calculate(), calculated: true };
}

type RowText = Pick<TraceRow, 'name' | 'unit' | 'about'> & Partial<TraceRow>;

/** One row with one channel, times a factor. */
const single = (key: string, channel: ChannelName, row: RowText, scale = 1): Quantity => ({
  id: key,
  name: row.name,
  rows: [{ key, height: 74, colour: '--ink', ...row }],
  channels: [channel],
  read: (columns, count) => [{ values: column(columns, channel, count, scale) }],
});

/** A row for each wheel, on the same scale. */
const wheels = (
  key: string,
  name: string,
  row: RowText,
  channels: readonly ChannelName[],
  read: (wheel: 'Fl' | 'Fr' | 'Rl' | 'Rr', columns: LapColumns, count: number) => Series,
): Quantity => ({
  id: key,
  name,
  rows: WHEELS.map((wheel) => ({
    key: `${key}${wheel}`,
    height: WHEEL_HEIGHT,
    colour: '--ink',
    ...row,
    name: `${row.name} ${wheel}`,
    group: name,
  })),
  channels,
  read: (columns, count) => CORNERS.map((wheel) => read(wheel, columns, count)),
});

const CORNERS = ['Fl', 'Fr', 'Rl', 'Rr'] as const;

type WheelChannel = {
  [Name in ChannelName]: Name extends `${infer Base}Fl` ? Base : never;
}[ChannelName];

const ofWheels = (name: WheelChannel): readonly ChannelName[] =>
  CORNERS.map((wheel) => `${name}${wheel}` as ChannelName);

/** One channel for each wheel, times a factor. */
const wheelChannel = (channel: WheelChannel, name: string, row: RowText, scale = 1): Quantity =>
  wheels(channel, name, row, ofWheels(channel), (wheel, columns, count) => ({
    values: column(columns, `${channel}${wheel}` as ChannelName, count, scale),
  }));

const forwardG: Quantity = {
  id: 'forwardG',
  name: 'Forward G',
  rows: [
    {
      key: 'forwardG',
      name: 'Forward G',
      unit: 'g',
      height: 90,
      colour: '--ink',
      range: 'centred',
      decimals: 2,
      about: 'How hard the car accelerates. Below zero it slows down.',
    },
  ],
  channels: ['accelerationLongitudinal', 'speed'],
  read: (columns, count) => [
    recordedOr(column(columns, 'accelerationLongitudinal', count, 1 / GRAVITY), () =>
      slope(
        column(columns, 'speed', count, 1 / GRAVITY),
        column(columns, 'simulationTime', count),
        G_SECONDS,
      ),
    ),
  ],
};

const power: Quantity = {
  id: 'power',
  name: 'Power',
  rows: [
    {
      key: 'power',
      name: 'Power',
      unit: 'kW',
      height: 74,
      colour: '--ink',
      about: 'The torque times the engine speed. Always calculated.',
    },
  ],
  channels: ['engineTorqueNewtonMetres', 'engineRpm'],
  read: (columns, count) => {
    const turns = column(columns, 'engineRpm', count, (2 * Math.PI) / 60);
    const torque = column(columns, 'engineTorqueNewtonMetres', count);
    return [{ values: torque.map((value, i) => (value * turns[i]!) / 1000), calculated: true }];
  },
};

const roll: Quantity = {
  id: 'roll',
  name: 'Roll',
  rows: (['front', 'rear'] as const).map((end) => ({
    key: `${end}Roll`,
    name: `Roll ${end}`,
    group: 'Roll',
    unit: '°',
    height: WHEEL_HEIGHT,
    colour: '--ink',
    range: 'centred' as const,
    decimals: 1,
    about: 'How far each end of the car leans.',
  })),
  channels: ['frontRollAngle', 'rearRollAngle'],
  read: (columns, count) =>
    (['frontRollAngle', 'rearRollAngle'] as const).map((name) => ({
      values: column(columns, name, count, DEGREES),
    })),
};

const brakeBalance: Quantity = {
  id: 'brakeBalance',
  name: 'Brake balance',
  rows: [
    {
      key: 'brakeBalance',
      name: 'Brake balance',
      unit: '% front',
      height: WHEEL_HEIGHT,
      colour: '--ink',
      decimals: 1,
      about: 'How much of the braking is done by the front wheels.',
    },
  ],
  channels: ['brakeBias'],
  // RaceRoom gives the share of the rear wheels.
  read: (columns, count) => [
    { values: column(columns, 'brakeBias', count).map((rear) => (1 - rear) * 100) },
  ],
};

const tyreTemperature = wheels(
  'tyreTemperature',
  'Tyre temperature',
  { name: 'Tyre', unit: '°C', about: 'The tread, on average from the inner to the outer edge.' },
  (['Inner', 'Middle', 'Outer'] as const).flatMap((part) =>
    CORNERS.map((wheel) => `tyreTemp${wheel}${part}` as const),
  ),
  (wheel, columns, count) => {
    const [inner, middle, outer] = (['Inner', 'Middle', 'Outer'] as const).map((part) =>
      column(columns, `tyreTemp${wheel}${part}`, count),
    );
    return { values: middle!.map((value, i) => (inner![i]! + value + outer![i]!) / 3) };
  },
);

const suspensionSpeed = wheels(
  'suspensionSpeed',
  'Damper speed',
  {
    name: 'Damper',
    unit: 'mm/s',
    range: 'centred',
    about: 'How fast the suspension moves. Above zero it is being compressed.',
  },
  [...ofWheels('suspensionVelocity'), ...ofWheels('suspensionTravel')],
  (wheel, columns, count) =>
    recordedOr(column(columns, `suspensionVelocity${wheel}`, count, 1000), () =>
      slope(
        column(columns, `suspensionTravel${wheel}`, count, 1000),
        column(columns, 'simulationTime', count),
        SUSPENSION_SECONDS,
      ),
    ),
);

const slip = wheels(
  'slip',
  'Wheel slip',
  {
    name: 'Slip',
    unit: '%',
    decimals: 1,
    about:
      'How much faster the wheel turns than the car drives. Far below zero it locks, and far above it spins. A wheel that only rolls can be a few percent from zero, and in a corner the outer wheels go further than the inner ones. Always calculated.',
  },
  [...ofWheels('wheelSpeed'), 'speed'],
  (wheel, columns, count) => {
    const speed = column(columns, 'speed', count);
    return {
      values: column(columns, `wheelSpeed${wheel}`, count).map((value, i) =>
        speed[i]! >= SLOWEST_FOR_SLIP ? (value / speed[i]! - 1) * 100 : Number.NaN,
      ),
      calculated: true,
    };
  },
);

const sidewaysG = single(
  'sidewaysG',
  'accelerationLateral',
  {
    name: 'Sideways G',
    unit: 'g',
    height: 90,
    range: 'centred',
    decimals: 2,
    about: 'How hard the car turns. Below zero is to the left, as for the steering.',
  },
  1 / GRAVITY,
);
const yawRate = single(
  'yawRate',
  'yawRate',
  {
    name: 'Rotation',
    unit: '°/s',
    range: 'centred',
    about: 'How fast the car turns round itself. Compare it with the steering.',
  },
  DEGREES,
);
const torque = single('torque', 'engineTorqueNewtonMetres', {
  name: 'Torque',
  unit: 'Nm',
  about: 'What the engine gives.',
});
const turbo = single('turbo', 'turboPressureBar', {
  name: 'Turbo',
  unit: 'bar',
  height: WHEEL_HEIGHT,
  decimals: 2,
  about: 'The pressure from the turbo.',
});
const downforce = single(
  'downforce',
  'downforceNewtons',
  {
    name: 'Downforce',
    unit: 'kN',
    decimals: 1,
    about: 'How hard the air presses the car down.',
  },
  1 / 1000,
);
const tyrePressure = wheelChannel('tyrePressure', 'Tyre pressure', {
  name: 'Pressure',
  unit: 'kPa',
  decimals: 1,
  about: 'The pressure in the tyre.',
});
const tyreLoad = wheelChannel(
  'tyreLoadNewtons',
  'Tyre load',
  { name: 'Load', unit: 'kN', decimals: 1, about: 'How hard the tyre is pressed on the road.' },
  1 / 1000,
);
const camber = wheelChannel(
  'camber',
  'Camber',
  {
    name: 'Camber',
    unit: '°',
    decimals: 1,
    about: 'How far the wheel leans. Below zero its top leans in towards the car.',
  },
  DEGREES,
);
const brakeTemperature = wheelChannel('brakeTemp', 'Brake temperature', {
  name: 'Disc',
  unit: '°C',
  about: 'The temperature of the brake.',
});
const brakePressure = wheelChannel('brakePressure', 'Brake force', {
  name: 'Force',
  unit: 'kN',
  decimals: 1,
  about: 'How hard the brake is pressed on, after the balance and ABS.',
});
const suspensionTravel = wheelChannel(
  'suspensionTravel',
  'Suspension travel',
  { name: 'Travel', unit: 'mm', about: 'How far the suspension is compressed.' },
  1000,
);
const rideHeight = wheelChannel(
  'rideHeight',
  'Ride height',
  { name: 'Height', unit: 'mm', about: 'How high the car is over the road at that wheel.' },
  1000,
);

const CLOCK = ['simulationTime', 'trackPositionFraction'] as const;

/** Reads some quantities on their own, at the same places as everything else on the lap. */
const readerOf = (quantities: readonly Quantity[]): TraceReader => ({
  channels: [...new Set([...CLOCK, ...quantities.flatMap(({ channels }) => channels)])],
  read: (columns, count) => {
    const all = quantities.flatMap((quantity) => {
      const series = quantity.read(columns, count);
      return quantity.rows.map((row, i) => ({ key: row.key, ...series[i]! }));
    });

    return {
      time: column(columns, 'simulationTime', count).map(positionTime),
      fraction: column(columns, 'trackPositionFraction', count),
      lines: Object.fromEntries(all.map(({ key, values }) => [key, values])),
      steps: {},
      calculated: all
        .filter(({ values, calculated }) => calculated === true && isKnown(values))
        .map(({ key }) => key),
    };
  },
});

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
