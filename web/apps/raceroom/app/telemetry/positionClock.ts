/** RaceRoom moves the cars 40 times a second. */
const UPDATE_SECONDS = 0.025;

/** When in each period it does so, on the same clock as `simulationTime`. */
const UPDATE_OFFSET_SECONDS = 0.0025;

/**
 * When the car was where `trackPositionFraction` says, given the time that sample was taken.
 *
 * The collector reads about 62 times a second, so many samples repeat a position that is up to 25 ms
 * old. That is as much as most corners gain or lose. The updates follow the simulation clock exactly:
 * in 357,000 recorded samples the position changed when this says it should in more than 99.8 %, and the
 * typical error fell from 7.5 ms to 0.13 ms.
 */
export function positionTime(simulationTime: number): number {
  // The clock counts in steps of 2.5 ms, so half a step is enough to absorb rounding.
  const updates = Math.floor((simulationTime - UPDATE_OFFSET_SECONDS + 0.00125) / UPDATE_SECONDS);

  return updates * UPDATE_SECONDS + UPDATE_OFFSET_SECONDS;
}
