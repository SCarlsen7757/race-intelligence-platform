import { useMemo } from 'react';
import { Term, Terms } from '../guide/Terms';
import type { Chart, ChartProps } from '../layout/catalogue';
import { leastTable } from '../layout/parts';
import type { ReadyTab } from '../layout/TabStore';
import { SECTOR_PARTS, SectorTable } from '../race/BestSectors';
import { ComputerMark } from '../race/ComputerMark';
import { EACH_SIDE, LapCanvas, lapTimes, positions } from '../race/LapCharts';
import { LapSectors } from './LapSectors';
import { booked, gapLines, histories } from './lines';
import { Result } from './Result';
import { useStoredRace, type StoredRace } from './session';
import { Stints } from './Stints';

const NO_LAPS = 'No laps';
export const NOT_SAVED = 'The other cars were not saved';

const inRace = ({ isRace, timing }: StoredRace) =>
  !isRace ? 'Only in a race' : timing ? null : NOT_SAVED;

function Positions() {
  const { cars, names, driver } = useStoredRace();
  const drawing = useMemo(
    () =>
      positions(
        booked(cars),
        driver.key,
        names,
        cars.filter(({ finished }) => !finished).map(({ key }) => key),
      ),
    [cars, names, driver],
  );

  return drawing === null ? <Empty /> : <LapCanvas name="Positions" drawing={drawing} />;
}

function Gaps() {
  const { cars, names, driver } = useStoredRace();
  const drawing = useMemo(() => gapLines(driver, cars, names), [driver, cars, names]);

  return drawing === null ? <Empty /> : <LapCanvas name="Gaps" drawing={drawing} />;
}

function LapTimes() {
  const { cars, names, driver } = useStoredRace();
  const drawing = useMemo(() => {
    const rivals = cars.filter(({ simCarClassId }) => simCarClassId === driver.simCarClassId);
    const at = rivals.indexOf(driver);
    const around = rivals.slice(Math.max(0, at - EACH_SIDE), at + EACH_SIDE + 1);
    const shown = [driver, ...around.filter((car) => car !== driver)];

    return lapTimes(
      shown.map(({ key }) => key),
      histories(shown),
      names,
    );
  }, [cars, names, driver]);

  return drawing === null ? <Empty /> : <LapCanvas name="Lap times" drawing={drawing} />;
}

const Empty = () => <p className="race__state">{NO_LAPS}</p>;

function BestSectors({ show }: ChartProps) {
  const { cars, driver, select } = useStoredRace();

  return (
    <SectorTable
      drivers={cars.map(({ key, displayName, isComputer, bestSectors, bestLapMs }) => ({
        key,
        name: displayName,
        isComputer,
        sectors: bestSectors,
        bestLapMs,
      }))}
      selected={driver.key}
      select={select}
      show={show}
    />
  );
}

/** The charts about everybody in a stored session. */
export const STORED_CHARTS: readonly Chart<StoredRace>[] = [
  {
    id: 'result',
    name: 'Result',
    subject: 'Race',
    least: { width: 380, height: 160 },
    about: 'Where everybody finished, how far behind, and where they started.',
    Terms: ResultTerms,
    missing: inRace,
    Component: Result,
  },
  {
    id: 'positions',
    name: 'Positions',
    subject: 'Race',
    least: { width: 280, height: 170 },
    about: 'The place of every car, lap by lap.',
    Terms: PositionTerms,
    missing: inRace,
    Component: Positions,
  },
  {
    id: 'race-gaps',
    name: 'Gaps',
    subject: 'Race',
    least: { width: 280, height: 150 },
    about: 'How far everybody was from the driver at the end of every lap.',
    Terms: GapTerms,
    missing: inRace,
    Component: Gaps,
  },
  {
    id: 'stints',
    name: 'Stints',
    subject: 'Race',
    least: { width: 340, height: 160 },
    about: 'When everybody stopped, and how fast they were in between.',
    Terms: StintTerms,
    missing: inRace,
    Component: Stints,
  },
  {
    id: 'lap-times',
    name: 'Lap times',
    subject: 'Laps',
    least: { width: 280, height: 150 },
    about: 'The laps of the driver and the cars around.',
    Terms: LapTimeTerms,
    Component: LapTimes,
  },
  {
    id: 'lap-sectors',
    name: 'Laps and sectors',
    subject: 'Laps',
    least: { width: 360, height: 160 },
    about: 'Every lap of the driver, and the best lap that their sectors would make.',
    Terms: LapSectorTerms,
    missing: ({ driver }) => (driver.laps.length === 0 ? NO_LAPS : null),
    Component: LapSectors,
  },
  {
    id: 'best-sectors',
    name: 'Best sectors',
    subject: 'Laps',
    least: { width: 360, height: 120 },
    about: 'The best sectors of everybody, and the lap they would make together.',
    Terms: SectorTerms,
    missing: ({ timing }) => (timing ? null : NOT_SAVED),
    parts: SECTOR_PARTS,
    leastWith: leastTable(SECTOR_PARTS, 120),
    Component: BestSectors,
  },
];

export const RACE_TAB: ReadyTab = {
  id: 'race',
  name: 'Race',
  pane: {
    split: 'row',
    parts: [
      { size: 0.3, pane: { chart: 'result' } },
      {
        size: 0.4,
        pane: {
          split: 'column',
          parts: [
            { size: 0.5, pane: { chart: 'positions' } },
            { size: 0.5, pane: { chart: 'race-gaps' } },
          ],
        },
      },
      { size: 0.3, pane: { chart: 'stints' } },
    ],
  },
};

export const PACE_TAB: ReadyTab = {
  id: 'pace',
  name: 'Pace',
  pane: {
    split: 'row',
    parts: [
      { size: 0.32, pane: { chart: 'lap-sectors' } },
      {
        size: 0.68,
        pane: {
          split: 'column',
          parts: [
            { size: 0.5, pane: { chart: 'lap-times' } },
            { size: 0.5, pane: { chart: 'best-sectors' } },
          ],
        },
      },
    ],
  },
};

function ResultTerms() {
  return (
    <Terms>
      <Term name={<b>Bold name</b>}>The driver whose telemetry was stored.</Term>
      <Term name={<ComputerMark />}>The game drove the car, and not a player.</Term>
      <Term name="Behind">
        Seconds behind the winner at the flag, or whole laps. DNF is out of the race.
      </Term>
      <Term name="Dimmed">Was not seen to finish. These come last, by how far they got.</Term>
      <Term name="Best">The best valid lap.</Term>
    </Terms>
  );
}

function PositionTerms() {
  return (
    <Terms>
      <Term name="Lines">
        One for each car, with the driver in white. They begin on the grid, when the recording did.
      </Term>
      <Term name="Squares">Laps on which the car was in the pits.</Term>
    </Terms>
  );
}

function GapTerms() {
  return (
    <Terms>
      <Term name="White line">
        The driver. The others are above it when they were ahead at the end of that lap, and below
        it when they were behind.
      </Term>
      <Term name="Other lines">
        The four that were nearest through the race are brighter, and the chart is as high as they
        need. The rest are cut off.
      </Term>
    </Terms>
  );
}

function StintTerms() {
  return (
    <Terms>
      <Term name="Bars">
        One for each stint, with the number of laps in it and the middle lap time. The laps from the
        grid, into the pits and out of them are not part of that time.
      </Term>
      <Term name="In the pits">
        From one end of the pit lane to the other, all visits together. Within a second.
      </Term>
    </Terms>
  );
}

function LapTimeTerms() {
  return (
    <Terms>
      <Term name="Lines">
        The driver in white, and the two of the same class on each side in the result. Faster is
        lower.
      </Term>
      <Term name="Gap in a line">
        A lap that was more than 6 % slower than that car&apos;s best one, such as one with a stop.
      </Term>
    </Terms>
  );
}

function LapSectorTerms() {
  return (
    <Terms>
      <Term name="Possible">
        The driver&apos;s best sectors, from whichever valid laps they are, and the lap they make
        together.
      </Term>
      <Term name={<span className="best">21.482</span>} label="Coloured time">
        The driver&apos;s own best.
      </Term>
      <Term name="In, 25 s">
        Came into the pits on that lap, and was 25 seconds in the pit lane.
      </Term>
    </Terms>
  );
}

function SectorTerms() {
  return (
    <Terms>
      <Term name="Together">The lap time if all three had been in the same lap.</Term>
    </Terms>
  );
}
