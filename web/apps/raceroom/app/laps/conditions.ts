import type { Condition, TraceReader } from '@race-intelligence/shared/compare/simLaps.ts';

/** Percent of the pedal. Below this it is only resting under the foot. */
export const PRESSED = 5;
export const ACCELERATING = 50;
export const FULL_THROTTLE = 95;

/** What the charts can be limited to. `read` has to know both pedals. */
export function conditionsOf({ read }: Pick<TraceReader, 'read'>): readonly Condition[] {
  const reader: TraceReader = {
    channels: ['simulationTime', 'trackPositionFraction', 'brake', 'throttle'],
    read,
  };
  const pedals = (
    id: string,
    name: string,
    about: string,
    is: (brake: number, throttle: number) => boolean,
  ): Condition => ({
    id,
    name,
    about,
    reader,
    is: ({ lines }) => {
      const { brake, throttle } = lines;
      return (at) => is(brake![at]!, throttle![at]!);
    },
  });

  return [
    pedals('braking', 'Braking', `More than ${PRESSED} % brake.`, (brake) => brake > PRESSED),
    pedals(
      'accelerating',
      'Accelerating',
      `More than ${ACCELERATING} % throttle.`,
      (_, throttle) => throttle > ACCELERATING,
    ),
    pedals(
      'full-throttle',
      'Full throttle',
      `More than ${FULL_THROTTLE} % throttle.`,
      (_, throttle) => throttle > FULL_THROTTLE,
    ),
    pedals(
      'rolling',
      'No pedals',
      `No more than ${PRESSED} % of either.`,
      (brake, throttle) => brake <= PRESSED && throttle <= PRESSED,
    ),
    pedals(
      'both-pedals',
      'Both pedals',
      `More than ${PRESSED} % of each.`,
      (brake, throttle) => brake > PRESSED && throttle > PRESSED,
    ),
  ];
}
