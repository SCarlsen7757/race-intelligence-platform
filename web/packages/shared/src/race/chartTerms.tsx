import {
  CircleLabel,
  CLASSES,
  COMPUTER,
  dashed,
  GREEN,
  NOT_VALID,
  solid,
  TELEMETRY,
  YELLOW,
} from '../guide/marks';
import type { GuideTerm } from '../guide/page';

/* How to read the live charts. What is in each of them is explained by its parts. */

export const TIMING_TERMS: readonly GuideTerm[] = [
  { name: 'Click on a driver', about: 'Shows that driver in all charts on the screen.' },
  TELEMETRY,
  COMPUTER,
  CLASSES,
  NOT_VALID,
  {
    name: 'Few columns',
    about:
      'In a small chart, those that matter least are left out. Those that you have chosen yourself stay.',
  },
];

export const FIGURE_TERMS: readonly GuideTerm[] = [
  {
    name: 'Closer, further',
    about: 'How much the gap has changed over the last lap of the driver.',
  },
  {
    name: 'Level on lap 14',
    about:
      'When the gap is gone, if it gets smaller by as much on every lap. Only shown when that is before the end.',
  },
  {
    name: 'Estimate',
    about:
      'The race ends on the clock. The laps left are the time left at the recent pace of the leader.',
  },
];

export const LAP_TERMS: readonly GuideTerm[] = [
  solid('The lap in progress.'),
  dashed(
    'The best valid lap seen since this page was opened. It takes a whole lap to get one. It is kept while you look at another driver.',
  ),
  {
    name: 'No time lost',
    about: 'The page was opened during the lap. It is there from the next one.',
  },
];

export const RECENT_TERMS: readonly GuideTerm[] = [
  solid(
    'What the driver has just done. Now is at the right edge, and there is a line for each second.',
  ),
  dashed('What the driver did at the same places on the lap before, valid or not.'),
  {
    name: 'Brakes to the right of the dashed line',
    about: 'The driver braked later than on the lap before.',
  },
];

export const GAP_TERMS: readonly GuideTerm[] = [
  { name: 'Above zero', about: 'The two cars ahead.' },
  { name: 'Below zero', about: 'The two cars behind.' },
  {
    name: 'One line',
    about:
      'Always belongs to the same car, also when it has changed position. It goes ten laps back.',
  },
];

export const LAP_TIME_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The driver. Faster is lower.' },
  { name: 'Other lines', about: 'The two nearest cars of the same class on each side.' },
  {
    name: 'Gap in a line',
    about:
      'A lap that was more than 6 % slower than the best one of that car, such as one with a stop.',
  },
];

export const POSITION_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The driver. There is one line for each car.' },
  { name: 'Squares', about: 'Laps on which the car was in the pits.' },
  { name: 'Where they begin', about: 'At the start, or when this page was opened.' },
];

export const HAPPENING_TERMS: readonly GuideTerm[] = [
  { name: 'Lap', about: 'The lap of that car, or of the leader when it is about everybody.' },
  { name: 'Not from the start', about: 'Only what has happened since this page was opened.' },
];

export const SECTOR_TERMS: readonly GuideTerm[] = [
  {
    name: 'Which laps count',
    about: 'The best lap, and every valid lap that has ended since this page was opened.',
  },
];

export const BOARD_TERMS: readonly GuideTerm[] = [YELLOW, GREEN];

export const LAPS_DRIVEN_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The last stop. The laps below it were before it.' },
];

export const CIRCLE_TERMS: readonly GuideTerm[] = [
  {
    name: 'The circle',
    about:
      'One lap, clockwise from the start line at the top. The same distance is the same time anywhere on it.',
  },
  {
    name: 'White label',
    mark: <CircleLabel kind="chosen" text="ASH" />,
    about: 'The driver you have chosen.',
  },
  {
    name: 'Filled label',
    mark: <CircleLabel kind="telemetry" text="QUI" />,
    about: 'Sends telemetry. The colour is the class.',
  },
  {
    name: 'Label with only a border',
    mark: <CircleLabel kind="other" text="BLU" />,
    about: 'Only timing, and no telemetry.',
  },
  {
    name: 'Grey labels',
    mark: (
      <>
        <CircleLabel kind="plain-telemetry" text="QUI" /> <CircleLabel kind="plain" text="BLU" />
      </>
    ),
    about: 'The same two, when all cars are in one class.',
  },
  {
    name: 'Label with a thick white border',
    mark: <CircleLabel kind="near" text="COL" />,
    about: 'The driver would come out right in front of or behind this car.',
  },
  {
    name: 'Dashed label',
    mark: <CircleLabel kind="rejoin" text="P7" />,
    about:
      'Where the driver comes out after stopping now. The white mark on the circle is one second to each side.',
  },
  {
    name: 'Inside the circle',
    about: 'Cars in the pits. A bold name sends telemetry.',
  },
  {
    name: 'Seconds on a label',
    about:
      'How far that car is behind yours on the track, so a car just in front is almost a lap behind. 1L is one lap down.',
  },
  { ...YELLOW, about: 'That part of the circle is under yellow.' },
  { ...GREEN, about: 'It has cleared. That part of the circle flashes for three seconds.' },
  {
    name: 'By distance',
    about: 'Nobody has been seen for a whole lap yet, so the circle is by metres instead of time.',
  },
  {
    name: 'Choose a driver',
    about:
      'Click on a label, a mark on the circle or a name in the pits. With the keyboard, go round with the arrow keys and press Enter.',
  },
];

export const STOP_TERMS: readonly GuideTerm[] = [
  {
    name: 'Lost in a stop',
    about:
      'What a stop costs against driving on. The middle one of the stops seen since this page was opened, by cars of the same class if there are any. Drive-throughs do not count, and neither do stops while everybody was slow.',
  },
  {
    name: 'Typed in',
    about:
      'Type a number when your stop will be longer or shorter than most. It is used until you take it away.',
  },
  {
    name: 'P7, 1.2 s shorter stop',
    about: 'The smallest change to the stop that gives another position. Shown up to 3 s.',
  },
  {
    name: 'Behind the cars now in the pits',
    about: 'The position if they all come out in front.',
  },
];
