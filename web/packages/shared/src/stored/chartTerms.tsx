import { COMPUTER, TELEMETRY } from '../guide/marks';
import type { GuideTerm } from '../guide/page';

/* How to read the charts of a stored session. */

export const RESULT_TERMS: readonly GuideTerm[] = [
  TELEMETRY,
  COMPUTER,
  {
    name: 'Behind',
    about: 'Seconds behind the winner at the flag, or whole laps. DNF is out of the race.',
  },
  {
    name: 'Dimmed',
    about: 'Was not seen to finish. These come last, by how far they got.',
  },
  { name: 'Best', about: 'The best valid lap.' },
];

export const POSITION_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The driver. There is one line for each car.' },
  { name: 'Squares', about: 'Laps on which the car was in the pits.' },
  { name: 'Where they begin', about: 'On the grid, when the recording did.' },
];

export const GAP_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The driver, always at zero.' },
  { name: 'Above it', about: 'Cars that were ahead at the end of that lap.' },
  { name: 'Below it', about: 'Cars that were behind.' },
  {
    name: 'Brighter lines',
    about:
      'The four that were nearest through the race. The chart is as high as they need, and the rest are cut off.',
  },
];

export const STINT_TERMS: readonly GuideTerm[] = [
  {
    name: 'Bars',
    about: 'One for each stint, with the number of laps in it and the middle lap time.',
  },
  {
    name: 'Laps that do not count',
    about: 'Those from the grid, into the pits and out of them are not part of that time.',
  },
  {
    name: 'In the pits',
    about: 'From one end of the pit lane to the other, all visits together. Within a second.',
  },
];

export const LAP_TIME_TERMS: readonly GuideTerm[] = [
  { name: 'White line', about: 'The driver. Faster is lower.' },
  { name: 'Other lines', about: 'The two of the same class on each side in the result.' },
  {
    name: 'Gap in a line',
    about:
      'A lap that was more than 6 % slower than the best one of that car, such as one with a stop.',
  },
];

export const LAP_SECTOR_TERMS: readonly GuideTerm[] = [
  {
    name: 'Possible',
    about:
      'The best sectors of the driver, from whichever valid laps they are, and the lap they make together.',
  },
  {
    name: 'Coloured time',
    mark: <span className="best">21.482</span>,
    about: 'The best one of the driver.',
  },
  {
    name: 'In, 25 s',
    about: 'Came into the pits on that lap, and was 25 seconds in the pit lane.',
  },
];
