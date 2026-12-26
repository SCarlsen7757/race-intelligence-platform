import { useMemo } from 'react';
import type { Chart, ChartProps } from '../layout/catalogue';
import { leastTable } from '../layout/parts';
import type { ReadyTab } from '../layout/TabStore';
import { SECTOR_PARTS, SectorTable } from '../race/BestSectors';
import { classKey } from '../race/classes';
import { EACH_SIDE, LapCanvas, lapTimes, positions } from '../race/LapCharts';
import { useSimBase } from '../sim/sim';
import { LapSectors } from './LapSectors';
import {
  GAP_TERMS,
  LAP_SECTOR_TERMS,
  LAP_TIME_TERMS,
  POSITION_TERMS,
  RESULT_TERMS,
  STINT_TERMS,
} from './chartTerms';
import { booked, gapLines, histories } from './lines';
import { Result } from './Result';
import { useStoredRace, type StoredRace } from './session';
import { Stints } from './Stints';

const NO_LAPS = 'No laps';
export const NOT_SAVED = 'The other cars were not saved';
const NOT_TIMED = 'This driver is not in the timing';

const inRace = {
  needs: 'A race that was stored with the timing of everybody.',
  missing: ({ isRace, timing }: StoredRace) =>
    !isRace ? 'Only in a race' : timing ? null : NOT_SAVED,
};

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
  const { carClassGroup } = useSimBase();
  const drawing = useMemo(() => {
    const own = classKey(carClassGroup, driver.simCarClassId);
    const rivals = cars.filter((car) => classKey(carClassGroup, car.simCarClassId) === own);
    const at = rivals.indexOf(driver);
    const around = at < 0 ? [] : rivals.slice(Math.max(0, at - EACH_SIDE), at + EACH_SIDE + 1);
    const shown = [driver, ...around.filter((car) => car !== driver)];

    return lapTimes(
      shown.map(({ key }) => key),
      histories(shown),
      names,
    );
  }, [cars, names, driver, carClassGroup]);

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
    terms: RESULT_TERMS,
    see: ['stored-stints', 'stored-positions'],
    ...inRace,
    Component: Result,
  },
  {
    id: 'positions',
    name: 'Positions',
    subject: 'Race',
    least: { width: 280, height: 170 },
    about: 'The place of every car, lap by lap.',
    terms: POSITION_TERMS,
    see: ['stored-race-gaps', 'stored-stints'],
    ...inRace,
    Component: Positions,
  },
  {
    id: 'race-gaps',
    name: 'Gaps',
    subject: 'Race',
    least: { width: 280, height: 150 },
    about: 'How far everybody was from the driver at the end of every lap.',
    terms: GAP_TERMS,
    see: ['stored-positions', 'stored-lap-times'],
    ...inRace,
    missing: (race) => inRace.missing(race) ?? (race.cars.includes(race.driver) ? null : NOT_TIMED),
    Component: Gaps,
  },
  {
    id: 'stints',
    name: 'Stints',
    subject: 'Race',
    least: { width: 340, height: 160 },
    about: 'When everybody stopped, and how fast they were in between.',
    terms: STINT_TERMS,
    see: ['stored-result', 'stored-lap-times'],
    ...inRace,
    Component: Stints,
  },
  {
    id: 'lap-times',
    name: 'Lap times',
    subject: 'Laps',
    least: { width: 280, height: 150 },
    about: 'The laps of the driver and the cars around.',
    terms: LAP_TIME_TERMS,
    see: ['stored-lap-sectors', 'stored-stints'],
    Component: LapTimes,
  },
  {
    id: 'lap-sectors',
    name: 'Laps and sectors',
    subject: 'Laps',
    least: { width: 360, height: 160 },
    about: 'Every lap of the driver, and the best lap that their sectors would make.',
    terms: LAP_SECTOR_TERMS,
    needs: 'A lap by the driver.',
    see: ['stored-best-sectors', 'compare'],
    missing: ({ driver }) => (driver.laps.length === 0 ? NO_LAPS : null),
    Component: LapSectors,
  },
  {
    id: 'best-sectors',
    name: 'Best sectors',
    subject: 'Laps',
    least: { width: 360, height: 120 },
    about: 'The best sectors of everybody, and the lap they would make together.',
    needs: 'A session that was stored with the timing of everybody.',
    see: ['stored-lap-sectors', 'stored-lap-times'],
    missing: ({ timing }) => (timing ? null : NOT_SAVED),
    parts: SECTOR_PARTS,
    leastWith: leastTable(SECTOR_PARTS, 120),
    Component: BestSectors,
  },
];

/** The comparison of laps. It is a page of its own, and not made of charts that can be moved. */
export const LAPS_TAB: ReadyTab = {
  id: 'laps',
  name: 'Laps',
  pane: { chart: 'laps' },
  fixed: true,
};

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
