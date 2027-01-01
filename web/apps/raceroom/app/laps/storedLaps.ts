import type {
  LapTrace,
  SimLaps,
  TraceReader,
  TraceRow,
} from '@race-intelligence/shared/compare/simLaps.ts';
import type { RaceRoomSample } from '../telemetry/channels.gen';
import { positionTime } from '../telemetry/positionClock';
import { CIRCUIT_MAP } from './circuitMap';
import { column } from './column';
import { conditionsOf, FULL_THROTTLE, PRESSED } from './conditions';
import { distributionsOf } from './distributions';
import { relationsOf } from './relations';
import { traceSets } from './traceSets';

type ChannelName = keyof RaceRoomSample;

/** When the car was where. */
const TIMING = [
  'simulationTime',
  'trackPositionFraction',
] as const satisfies readonly ChannelName[];

const CHANNELS = [
  ...TIMING,
  'sector',
  'speed',
  'brake',
  'throttle',
  'steering',
  'gear',
  'engineRpm',
  'clutch',
  'absActive',
  'tractionControlActive',
] as const satisfies readonly ChannelName[];

/** Shorter than this is a touch of the pedal and not the driver's decision. */
const HOLD_SECONDS = 0.1;

/** Off the brakes for this far, and the next time is for another corner. */
const BETWEEN_CORNERS_METERS = 80;
/** A corner starts this far before the brakes, so that braking late or early is part of it. */
const BEFORE_BRAKING_METERS = 30;

/** So close to the line, as a share of the lap, the sector number is still changing. */
const NEAR_LINE = 0.01;

/** A gear change passes through neutral for a few samples. This shows the gear and not the change. */
function engaged(gears: Float64Array): Float64Array {
  let last = Number.NaN;
  return gears.map((gear) => {
    if (gear !== 0) {
      // Reverse is none of them.
      last = gear > 0 ? gear : Number.NaN;
    }
    return last;
  });
}

/** The first place in a part from which the test holds long enough to be meant. It may hold on past the end. */
function firstHeld(
  lap: LapTrace,
  key: string,
  test: (value: number) => boolean,
  from: number,
  to: number,
): number | null {
  const values = lap.values[key]!;
  for (let start = from; start <= to; start++) {
    if (!test(values[start]!)) {
      continue;
    }

    let end = start;
    while (end + 1 < values.length && test(values[end + 1]!)) {
      end++;
    }

    if (lap.elapsed[end]! - lap.elapsed[start]! >= HOLD_SECONDS) {
      return start;
    }

    start = end;
  }

  return null;
}

const isBraking = (value: number) => value > PRESSED;
const isFullThrottle = (value: number) => value > FULL_THROTTLE;

/** Where the driver started to brake, also when that was before the part. */
function brakingStart(lap: LapTrace, from: number, to: number): number | null {
  let start = firstHeld(lap, 'brake', isBraking, from, to);
  if (start === from) {
    while (start > 0 && isBraking(lap.values.brake![start - 1]!)) {
      start--;
    }
  }

  return start;
}

function slowest(lap: LapTrace, from: number, to: number): number | null {
  const speed = lap.values.speed!;
  let at: number | null = null;
  for (let i = from; i <= to; i++) {
    if (!Number.isNaN(speed[i]!) && (at === null || speed[i]! < speed[at]!)) {
      at = i;
    }
  }

  return at;
}

/** Just before each place the lap brakes for a new corner. */
function corners(lap: LapTrace, metresPerStep: number): readonly number[] {
  const brake = lap.values.brake!;
  const found: number[] = [];
  let off = Infinity;

  for (let start = 0; start < brake.length; start++) {
    if (!isBraking(brake[start]!)) {
      off += metresPerStep;
      continue;
    }

    let end = start;
    while (end < brake.length - 1 && isBraking(brake[end]!)) {
      end++;
    }

    const held = lap.elapsed[end]! - lap.elapsed[start]! >= HOLD_SECONDS;
    if (off >= BETWEEN_CORNERS_METERS && held) {
      found.push(Math.max(0, Math.round(start - BEFORE_BRAKING_METERS / metresPerStep)));
    }

    off = 0;
    start = end;
  }

  return found;
}

/** What every lap is read with. The live screens have these too. */
const ROWS: readonly TraceRow[] = [
  {
    key: 'speed',
    name: 'Speed',
    unit: 'km/h',
    height: 192,
    raceHeight: 150,
    colour: '--ink',
    about: 'How fast the car goes.',
  },
  {
    key: 'brake',
    name: 'Brake',
    unit: '%',
    height: 74,
    raceHeight: 58,
    colour: '--brake',
    range: [0, 100],
    fill: true,
    aid: 'abs',
    about: 'How far the pedal is pressed. A bar along the top shows where ABS works.',
  },
  {
    key: 'throttle',
    name: 'Throttle',
    unit: '%',
    height: 74,
    raceHeight: 58,
    colour: '--throttle',
    range: [0, 100],
    fill: true,
    aid: 'tractionControl',
    about: 'How far the pedal is pressed. A bar along the top shows where traction control works.',
  },
  {
    key: 'steering',
    name: 'Steering',
    unit: '% of full lock',
    height: 74,
    colour: '--ink',
    range: 'centred',
    about: 'How far the wheel is turned. Below zero is to the left.',
  },
  {
    key: 'gear',
    name: 'Gear',
    unit: '',
    height: 56,
    colour: '--ink',
    step: true,
    about: 'The gear in use. Neutral during a change is left out.',
  },
  {
    key: 'engineSpeed',
    name: 'Engine speed',
    unit: 'rpm',
    height: 74,
    colour: '--ink',
    about: 'How fast the engine turns.',
  },
  {
    key: 'clutch',
    name: 'Clutch',
    unit: '%',
    height: 56,
    colour: '--ink',
    range: [0, 100],
    about: 'How far the pedal is pressed.',
  },
];

/**
 * Series that are read when they are first asked for. The last seconds are read with every frame, and
 * then only a few of them are shown.
 */
function onDemand(
  readers: Readonly<Record<string, () => Float64Array>>,
): Readonly<Record<string, Float64Array>> {
  const series: Record<string, Float64Array> = {};
  for (const [name, read] of Object.entries(readers)) {
    let known: Float64Array | undefined;
    Object.defineProperty(series, name, { enumerable: true, get: () => (known ??= read()) });
  }

  return series;
}

/** What every lap is loaded with. */
const READER: TraceReader = {
  channels: CHANNELS,

  read: (columns, count) => {
    const of = (name: ChannelName, scale?: number) => () => column(columns, name, count, scale);

    return {
      time: column(columns, 'simulationTime', count).map(positionTime),
      recorded: onDemand({ time: of('simulationTime'), gear: of('gear') }),
      fraction: column(columns, 'trackPositionFraction', count),
      lines: onDemand({
        speed: of('speed', 3.6),
        brake: of('brake', 100),
        throttle: of('throttle', 100),
        steering: of('steering', 100),
        engineSpeed: of('engineRpm'),
        clutch: of('clutch', 100),
      }),
      steps: onDemand({
        gear: () => engaged(of('gear')()),
        sector: of('sector'),
        abs: of('absActive'),
        tractionControl: of('tractionControlActive'),
      }),
    };
  },
};

/** One of the rows, without the channels of the others. */
const readerOfRow = (row: string): TraceReader => ({
  channels: [...TIMING, row === 'engineSpeed' ? 'engineRpm' : row],
  read: READER.read,
});

const TRACES = traceSets(ROWS);

/** RaceRoom's channels, as the Compare screen uses them. */
export const STORED_LAPS: SimLaps = {
  ...READER,
  timing: TIMING,

  rows: ROWS,
  ...TRACES,
  distributions: distributionsOf(TRACES.singles, readerOfRow),
  relations: relationsOf(ROWS, readerOfRow),
  conditions: conditionsOf(READER),
  map: CIRCUIT_MAP,

  recent: { name: 'Pedals', rows: ['brake', 'throttle'] },

  measures: [
    {
      name: 'Braking starts at',
      unit: '',
      decimals: 0,
      place: true,
      about: `The first place with more than ${PRESSED} % brake for at least ${HOLD_SECONDS} s.`,
      of: brakingStart,
    },
    {
      name: 'Lowest speed',
      unit: 'km/h',
      decimals: 1,
      about: 'The slowest the car goes in the marked part.',
      of: (lap, from, to) => {
        const at = slowest(lap, from, to);
        return at === null ? null : lap.values.speed![at]!;
      },
    },
    {
      name: 'Full throttle from',
      unit: '',
      decimals: 0,
      place: true,
      about: `After the lowest speed, the first place with more than ${FULL_THROTTLE} % throttle for at least ${HOLD_SECONDS} s.`,
      of: (lap, from, to) =>
        firstHeld(lap, 'throttle', isFullThrottle, slowest(lap, from, to) ?? from, to),
    },
    {
      name: 'Speed at the end',
      unit: 'km/h',
      decimals: 1,
      about: 'The speed the car takes with it out of the marked part.',
      of: (lap, _from, to) => lap.values.speed![to]!,
    },
  ],

  sectors: (lap) => {
    const sector = lap.values.sector!;
    const found: number[] = [];
    // RaceRoom counts 1, 2 and then 0, so only the place tells the line from a sector.
    const line = Math.round(NEAR_LINE * sector.length);
    for (let i = line; i < sector.length - line; i++) {
      if (sector[i]! !== sector[i - 1]! && !Number.isNaN(sector[i]! - sector[i - 1]!)) {
        found.push(i);
      }
    }

    return found;
  },

  corners,
};
