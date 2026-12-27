import { WHEELS } from '@race-intelligence/shared/guide/marks.tsx';
import type { GuideTerm } from '@race-intelligence/shared/guide/page.ts';

/* How to read the charts of the car, live and stored. */

const HOT_COLD = 'Hot, Cold';

const NEW_TYRES: GuideTerm = { name: 'White line', about: 'New tyres or more fuel.' };

export const WHEEL_TERMS: readonly GuideTerm[] = [WHEELS, NEW_TYRES];

export const TYRE_TEMPERATURE_TERMS: readonly GuideTerm[] = [
  {
    name: 'Three numbers',
    about: 'Across the tread as seen from above, so the two inner sides face each other.',
  },
  { name: 'Line', about: 'The middle of the tread.' },
  { name: 'Area', about: 'From the inner side of the tread to the outer.' },
  { name: 'Lighter band', about: 'The range that RaceRoom gives for the tyre.' },
  {
    name: HOT_COLD,
    mark: <mark>Hot</mark>,
    about: 'Some part of the tread is outside that range.',
  },
  ...WHEEL_TERMS,
];

export const TYRE_GRIP_TERMS: readonly GuideTerm[] = [
  {
    name: 'Lower than before',
    about:
      'The tyre slides more, or for longer. In a single corner it goes up and down too much to read.',
  },
  ...WHEEL_TERMS,
];

export const TYRE_WEAR_TERMS: readonly GuideTerm[] = [
  {
    name: 'Flat spot',
    mark: <mark>Flat spot</mark>,
    about: 'The tyre has been locked long enough to wear flat in one place.',
  },
  ...WHEEL_TERMS,
];

export const LIVE_TYRE_WEAR_TERMS: readonly GuideTerm[] = [
  {
    name: 'Dashed line',
    about:
      'Where the wear goes if it continues like the last five laps. It needs one lap on the tyres, and a race with a known end.',
  },
  ...TYRE_WEAR_TERMS,
];

export const BRAKE_TEMPERATURE_TERMS: readonly GuideTerm[] = [
  { name: 'Line', about: 'One step for each lap: the warmest that the brake was.' },
  ...WHEEL_TERMS,
];

export const LIVE_BRAKE_TEMPERATURE_TERMS: readonly GuideTerm[] = [
  { name: 'Number', about: 'The temperature now.' },
  {
    name: 'Hot',
    mark: <mark>Hot</mark>,
    about: 'Above the range of RaceRoom now, or during the last lap.',
  },
  {
    name: 'Cold',
    mark: <mark>Cold</mark>,
    about: 'Did not get up to the range on the whole of the last lap.',
  },
  ...BRAKE_TEMPERATURE_TERMS,
];

export const LIVE_FUEL_TERMS: readonly GuideTerm[] = [
  {
    name: 'Dashed line',
    about:
      'What is left if the car uses as much as on the last five laps. Spare fuel in the key figures counts in the same way.',
  },
  NEW_TYRES,
];

/** `numbers` says what is written about that lap. */
export const chosenLap = (numbers = 'The numbers are from the end of it.'): GuideTerm => ({
  name: 'Bar below the lines',
  about: `The chosen lap. ${numbers} Click on a lap to choose another one.`,
});

export const LAP_TIME_TERMS: readonly GuideTerm[] = [
  {
    name: 'Gap in the line',
    about:
      'A lap that was more than 6 % slower than the best valid one, such as one with a stop, or about as much faster. If none is valid, the fastest one is the best.',
  },
  chosenLap('The number is its time.'),
];

export const PEDALS_AND_GEARS_TERMS: readonly GuideTerm[] = [
  {
    name: 'Numbers',
    about:
      'Percent of what was recorded of the lap. The gears add up to all of it. The pedals do not, because the throttle can also be half open.',
  },
  {
    name: 'No pedals',
    about:
      'The car rolls. A driver who saves fuel lets it roll before the corners, and it goes up.',
  },
  { name: 'Lap', about: 'Click on one to choose it.' },
];

export const STINT_PACE_TERMS: readonly GuideTerm[] = [
  {
    name: 'Pace',
    about:
      'What a lap would have taken with an empty tank. A full tank makes the car slower, so without this a stint looks as if the tyres last longer than they do.',
  },
  {
    name: 'Fuel, % per 10 L',
    about:
      'How much of the lap time 10 litres cost, from 0 to 1. It is an assumption that you can change, because the laps cannot tell it: the tank gets emptier while the tyres get older. It is in the address, so a link has it too.',
  },
  {
    name: 'Dots',
    about:
      'One for each lap. Laps from the grid, into the pits and out of them, laps that are not valid, and laps more than 6 % slower than the best do not count.',
  },
  {
    name: 'Line, Lost per lap',
    about:
      'How much slower the laps get over the stint. Mostly that is the tyres, but traffic, the track and the driver are in it too. A few laps with a mistake hardly change it. It needs five laps.',
  },
  {
    name: 'Likely',
    about:
      'Where that most likely is, if the fuel costs what is said here. With few laps, or laps that vary much, it is wide. If it goes from below zero to above it, the laps do not say whether the car got slower.',
  },
  {
    name: 'Varies',
    about: 'How far a usual lap is from the line. Half of them are closer, and half further away.',
  },
  NEW_TYRES,
  chosenLap('The number is its pace.'),
];

export const STINT_TERMS: readonly GuideTerm[] = [
  {
    name: 'Lap time',
    about: 'The middle one. The laps from the grid, into the pits and out of them do not count.',
  },
  {
    name: 'Fuel, Wear',
    about: 'For each lap, on average. A new stint begins with new tyres or more fuel.',
  },
  { name: 'Tyre', about: 'The middle of the tread, on average.' },
];
