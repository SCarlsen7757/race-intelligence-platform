import { useState } from 'react';
import type { TowerRow } from '../live/contracts';
import { CircleDrawing } from '../race/CircleOfDoom';
import type { RaceCar } from '../race/RaceTracker';

/** A lap of this many seconds. */
const PACE = 90;

type Kind = { readonly tier?: TowerRow['tier']; readonly inPit?: boolean };

const car = (
  name: string,
  position: number,
  simCarClassId: string,
  laps: number,
  { tier = 'Observed', inPit = false }: Kind = {},
): RaceCar => ({
  row: {
    driverKey: name,
    displayName: name,
    isComputer: false,
    position,
    simCarClassId,
    currentSectorMs: [],
    previousSectorMs: [],
    bestSectorMs: [],
    pitStopStatus: 0,
    finishStatus: 0,
    tier,
  },
  share: laps % 1,
  laps,
  pace: PACE,
  inPit,
  stintFrom: null,
});

const CARS = [
  car('Blu', 1, 'a', 12.62),
  car('Ash', 2, 'a', 12.4, { tier: 'Self' }),
  car('Qui', 3, 'a', 12.29, { tier: 'Self' }),
  car('Fox', 4, 'a', 12.12),
  car('Col', 5, 'b', 11.99),
  car('Eri', 6, 'b', 11.86, { tier: 'Self' }),
  car('Nak', 7, 'b', 11.7),
  car('Pet', 8, 'b', 11.05, { inPit: true }),
];
const BEHIND = CARS[4]!;
const AHEAD = CARS[3]!;

const RACE = {
  cars: CARS,
  byTime: true,
  flags: [{ number: 2, flag: 'yellow', part: { from: 0.64, to: 0.8 } }],
} as const;
const NAMES = new Map(CARS.map(({ row }) => [row.driverKey, row.displayName.toUpperCase()]));
const CLASSES = new Map([
  ['a', 0],
  ['b', 1],
]);
const ASH = 'Ash';
/** Only worked out for the one that is chosen to begin with. */
const REJOIN = {
  lossSeconds: 32,
  rejoin: {
    share: 0.045,
    position: 4,
    worst: 4,
    change: null,
    ahead: { car: AHEAD, seconds: 6.8, lapsDown: 0 },
    behind: { car: BEHIND, seconds: 5, lapsDown: 0 },
  },
};
const NO_REJOIN = { lossSeconds: null, rejoin: null };

/** The circle with cars that do not exist, one of each kind. It can be tried out. */
export function CircleExample() {
  const [selected, select] = useState(ASH);

  return (
    <figure className="guide__circle">
      <CircleDrawing
        seconds
        race={RACE}
        selected={selected}
        select={select}
        names={NAMES}
        classes={CLASSES}
        stop={selected === ASH ? REJOIN : NO_REJOIN}
        stale={false}
      />
      <figcaption>An example with cars that do not exist. Click on one to choose it.</figcaption>
    </figure>
  );
}
