import type {
  Relation,
  RelationAxis,
  SimLaps,
  TraceReader,
  TraceRow,
} from '@race-intelligence/shared/compare/simLaps.ts';
import { WHEELS } from '../telemetry/contracts';
import { ACCELERATING, FULL_THROTTLE, PRESSED } from './conditions';
import { column } from './panes';
import {
  camber,
  downforce,
  forwardG,
  power,
  readerOf,
  rideHeight,
  roll,
  sidewaysG,
  slip,
  tyreGrip,
  tyreLoad,
  tyreTemperature,
  WHEEL_HEIGHT,
  type Quantity,
} from './quantities';

/** Halfway between the wheels at each end of the car. */
const endHeight: Quantity = {
  id: 'endHeight',
  name: 'Ride height',
  rows: ['Front', 'Rear'].map((end) => ({
    ...rideHeight.rows[0]!,
    key: `height${end}`,
    name: end,
    height: WHEEL_HEIGHT,
  })),
  channels: rideHeight.channels,
  read: (columns, count) => {
    const [fl, fr, rl, rr] = rideHeight.read(columns, count).map(({ values }) => values);
    const between = (left: Float64Array, right: Float64Array) => ({
      values: left.map((value, i) => (value + right[i]!) / 2),
    });
    return [between(fl!, fr!), between(rl!, rr!)];
  },
};

const together = (...readers: readonly TraceReader[]): TraceReader => ({
  channels: [...new Set(readers.flatMap(({ channels }) => channels))],
  read: (columns, count) => {
    const all = readers.map((reader) => reader.read(columns, count));
    return {
      ...all[0]!,
      lines: Object.assign({}, ...all.map(({ lines }) => lines)) as (typeof all)[0]['lines'],
      steps: {},
      calculated: all.flatMap(({ calculated = [] }) => calculated),
    };
  },
});

const wheels = (of: (wheel: string) => { x: string; y: string }) =>
  WHEELS.map((wheel) => ({ name: wheel, ...of(wheel) }));

const axis = ({ unit, range }: TraceRow, name: string): RelationAxis => ({
  name,
  unit,
  ...(range !== undefined && { range }),
});

/** `readerOfRow` is for the rows that every lap has. */
export function relationsOf(
  rows: readonly TraceRow[],
  readerOfRow: (row: string) => TraceReader,
): SimLaps['relations'] {
  const base = (key: string) => {
    const row = rows.find((other) => other.key === key)!;
    return axis(row, row.name);
  };
  const g = axis(sidewaysG.rows[0]!, 'Sideways');
  const bySpeed = (quantity: Quantity) => together(readerOfRow('speed'), readerOf([quantity]));
  const slipWhile = (
    id: string,
    name: string,
    pedal: 'brake' | 'throttle',
    above: number,
    about: string,
  ): Relation => ({
    id,
    name,
    x: base('speed'),
    y: axis(slip.rows[0]!, 'Slip'),
    plots: wheels((wheel) => ({ x: 'speed', y: `slip${wheel}` })),
    reader: together(bySpeed(slip), readerOfRow(pedal)),
    when: { series: pedal, above },
    line: 'middle',
    about,
  });

  const charts: readonly Relation[] = [
    {
      id: 'scatter-traction',
      name: 'Traction circle',
      x: g,
      y: axis(forwardG.rows[0]!, 'Forward G'),
      plots: [{ name: 'Car', x: 'sidewaysG', y: 'forwardG' }],
      reader: readerOf([sidewaysG, forwardG]),
      line: 'reach',
      about:
        'What the tyres give in every direction: braking below, accelerating above. The lines are how far each lap reached. Where the line of the lap is inside the other, there was more grip to use.',
    },
    {
      id: 'scatter-steering',
      name: 'Sideways G by steering',
      x: base('steering'),
      y: g,
      plots: [{ name: 'Car', x: 'steering', y: 'sidewaysG' }],
      reader: together(readerOfRow('steering'), readerOf([sidewaysG])),
      line: 'middle',
      about:
        'What turning the wheel gives. Where the line goes flat, the front tyres have no more grip.',
    },
    slipWhile(
      'scatter-slip-braking',
      'Slip when braking',
      'brake',
      PRESSED,
      `Only with more than ${PRESSED} % brake. Far below zero the wheel locks.`,
    ),
    slipWhile(
      'scatter-slip-accelerating',
      'Slip when accelerating',
      'throttle',
      ACCELERATING,
      `Only with more than ${ACCELERATING} % throttle. Far above zero the wheel spins.`,
    ),
    {
      id: 'scatter-ride-height',
      name: 'Ride height by speed',
      x: base('speed'),
      y: axis(endHeight.rows[0]!, 'Height'),
      plots: ['Front', 'Rear'].map((name) => ({ name, x: 'speed', y: `height${name}` })),
      reader: bySpeed(endHeight),
      line: 'middle',
      about: 'How far the air presses each end of the car down, halfway between its wheels.',
    },
    {
      id: 'scatter-downforce',
      name: 'Downforce by speed',
      x: base('speed'),
      y: axis(downforce.rows[0]!, 'Downforce'),
      plots: [{ name: 'Car', x: 'speed', y: 'downforce' }],
      reader: bySpeed(downforce),
      line: 'middle',
      about: 'How hard the air presses the car down.',
    },
    {
      id: 'scatter-roll',
      name: 'Rear roll by front roll',
      x: axis(roll.rows[0]!, 'Roll front'),
      y: axis(roll.rows[1]!, 'Roll rear'),
      plots: [{ name: 'Car', x: 'frontRoll', y: 'rearRoll' }],
      reader: readerOf([roll]),
      line: 'middle',
      about: 'Whether both ends lean as much. The steeper the line, the more the rear leans.',
    },
    {
      id: 'scatter-camber',
      name: 'Camber by sideways G',
      x: g,
      y: axis(camber.rows[0]!, 'Camber'),
      plots: wheels((wheel) => ({ x: 'sidewaysG', y: `camber${wheel}` })),
      reader: readerOf([sidewaysG, camber]),
      line: 'middle',
      about: 'How the wheels lean as the car turns.',
    },
    {
      id: 'scatter-tyre-load',
      name: 'Tyre load by camber',
      x: axis(camber.rows[0]!, 'Camber'),
      y: axis(tyreLoad.rows[0]!, 'Load'),
      plots: wheels((wheel) => ({ x: `camber${wheel}`, y: `tyreLoadNewtons${wheel}` })),
      reader: readerOf([camber, tyreLoad]),
      line: 'middle',
      about: 'How the wheel leans when the tyre has the most to carry.',
    },
    {
      id: 'scatter-grip-temperature',
      name: 'Tyre grip by temperature',
      x: axis(tyreTemperature.rows[0]!, 'Tyre temperature'),
      y: axis(tyreGrip.rows[0]!, 'Grip'),
      plots: wheels((wheel) => ({ x: `tyreTemperature${wheel}`, y: `tyreGrip${wheel}` })),
      reader: readerOf([tyreTemperature, tyreGrip]),
      line: 'middle',
      about: 'At which temperature of the tread the tyre has the most grip.',
    },
    {
      id: 'scatter-grip-load',
      name: 'Tyre grip by load',
      x: axis(tyreLoad.rows[0]!, 'Load'),
      y: axis(tyreGrip.rows[0]!, 'Grip'),
      plots: wheels((wheel) => ({ x: `tyreLoadNewtons${wheel}`, y: `tyreGrip${wheel}` })),
      reader: readerOf([tyreLoad, tyreGrip]),
      line: 'middle',
      about: 'Whether the tyre loses grip when it has more to carry.',
    },
    {
      id: 'scatter-engine-speed',
      name: 'Engine speed by speed',
      x: base('speed'),
      y: base('engineSpeed'),
      plots: [{ name: 'Car', x: 'speed', y: 'engineSpeed' }],
      reader: together(readerOfRow('speed'), readerOfRow('engineSpeed')),
      line: 'none',
      about:
        'The dots of each gear are on a line of their own. The end of it is where the driver changes gear. Only the lap is drawn, and not the reference.',
    },
    {
      id: 'scatter-power',
      name: 'Power by engine speed',
      x: base('engineSpeed'),
      y: axis(power.rows[0]!, 'Power'),
      plots: [{ name: 'Car', x: 'engineSpeed', y: 'power' }],
      reader: together(readerOfRow('engineSpeed'), readerOfRow('throttle'), readerOf([power])),
      when: { series: 'throttle', above: FULL_THROTTLE },
      line: 'middle',
      about: `The power curve of the engine. Only with more than ${FULL_THROTTLE} % throttle.`,
    },
  ];

  return {
    charts,
    pane: {
      split: 'row',
      parts: [
        column(0.28, {
          'scatter-traction': 0.5,
          'scatter-steering': 0.25,
          'scatter-engine-speed': 0.25,
        }),
        column(0.24, {
          'scatter-slip-braking': 1 / 3,
          'scatter-slip-accelerating': 1 / 3,
          'scatter-grip-load': 1 / 3,
        }),
        column(0.24, {
          'scatter-camber': 1 / 3,
          'scatter-tyre-load': 1 / 3,
          'scatter-grip-temperature': 1 / 3,
        }),
        column(0.24, {
          'scatter-ride-height': 0.25,
          'scatter-downforce': 0.25,
          'scatter-roll': 0.25,
          'scatter-power': 0.25,
        }),
      ],
    },
  };
}
