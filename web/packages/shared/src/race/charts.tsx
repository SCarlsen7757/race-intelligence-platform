import { CircleExample } from '../guide/CircleExample';
import type { TraceRow } from '../compare/simLaps';
import type { Chart } from '../layout/catalogue';
import { leastTable } from '../layout/parts';
import type { SimDefinition } from '../sim/sim';
import { Board, boardParts, BoardWarnings } from './Board';
import { CIRCLE_PARTS, CircleOfDoom, useAbsentInCircle } from './CircleOfDoom';
import { BestSectors, SECTOR_PARTS } from './BestSectors';
import {
  BOARD_TERMS,
  CIRCLE_TERMS,
  FIGURE_TERMS,
  GAP_TERMS,
  HAPPENING_TERMS,
  LAP_TERMS,
  LAP_TIME_TERMS,
  LAPS_DRIVEN_TERMS,
  POSITION_TERMS,
  RECENT_TERMS,
  SECTOR_TERMS,
  STOP_TERMS,
  TIMING_TERMS,
} from './chartTerms';
import { GapChart } from './GapChart';
import {
  BestLap,
  figureParts,
  Gap,
  KeyFigures,
  LapsLeft,
  LastLap,
  leastFigures,
  Position,
  useAbsentFigures,
  useAbsentWarnings,
  usualFigures,
} from './KeyFigures';
import { HAPPENINGS } from './RaceBook';
import { Happenings, useAbsentHappenings } from './Happenings';
import { LapTimes, Positions } from './LapCharts';
import { lapParts, LapsDriven, useAbsentLapColumns } from './LapsDriven';
import { lapRowParts, LiveLap, traceParts } from './LiveLap';
import { RecentRows } from './RecentRows';
import { RECENT_SECONDS } from './recent';
import { ofTelemetry } from './needsCollector';
import type { RaceSession } from './session';
import { TIMING_PARTS, TimingTable, useAbsentColumns, usualColumns } from './TimingTable';

const onlyInRace = {
  needs: 'A race.',
  missing: ({ isRace }: RaceSession) => (isRace ? null : 'Only in a race'),
};

/** One figure by itself. */
export const BOARD = {
  subject: 'Pit board',
  least: { width: 150, height: 150 },
  guide: 'live-figures',
};

/** The live charts that every simulator has, with its parts in them. */
const raceCharts = ({ laps: { rows }, race }: SimDefinition): readonly Chart<RaceSession>[] => [
  {
    id: 'timing',
    name: 'Timing',
    subject: 'Race',
    least: { width: 350, height: 120 },
    about: 'Every car, with its gaps and lap times.',
    terms: TIMING_TERMS,
    see: ['live-circle-of-doom', 'live-best-sectors', 'words'],
    parts: TIMING_PARTS,
    usual: usualColumns,
    leastWith: leastTable(TIMING_PARTS, 120),
    useAbsent: useAbsentColumns,
    Component: TimingTable,
  },
  {
    id: 'figures',
    name: 'Key figures',
    subject: 'Race',
    least: { width: 340, height: 195 },
    about: 'Position, gaps, laps left and fuel, and what is out of the ordinary.',
    terms: FIGURE_TERMS,
    see: ['live-board-warnings', 'live-gaps', 'pit-board'],
    parts: figureParts(race),
    usual: ({ isRace }) => usualFigures(figureParts(race), isRace),
    leastWith: leastFigures,
    useAbsent: useAbsentFigures,
    Component: KeyFigures,
  },
  {
    id: 'running-lap',
    name: 'Lap in progress',
    subject: 'Lap in progress',
    least: { width: 400, height: 250 },
    about: 'The lap being driven over the best one. Each of its rows is also a chart of its own.',
    terms: LAP_TERMS,
    see: ['live-recent', 'traces'],
    parts: lapRowParts(rows),
    usual: () => ['delta', ...idsOf(rows.filter(({ raceHeight }) => raceHeight !== undefined))],
    leastWith: (show) => ({ width: 400, height: 50 + 50 * show.length }),
    ...ofTelemetry,
    Component: LiveLap,
  },
  {
    id: 'gaps',
    name: 'Gaps',
    subject: 'Race',
    least: { width: 280, height: 150 },
    about: 'How far the cars around the driver have been over the last ten laps.',
    terms: GAP_TERMS,
    needs: 'A race, and the driver on the track.',
    see: ['live-figures', 'live-circle-of-doom'],
    missing: ({ isRace, driver }) =>
      !isRace ? 'Only in a race' : driver?.car == null ? 'The driver is not on the track' : null,
    Component: GapChart,
  },
  {
    id: 'circle-of-doom',
    name: 'Circle of Doom',
    subject: 'Race',
    least: { width: 340, height: 330 },
    about: 'The field round the lap, and where the driver comes out after a stop.',
    Example: CircleExample,
    terms: [...CIRCLE_TERMS, ...STOP_TERMS],
    see: ['live-timing', 'live-gaps', 'live-happenings'],
    parts: CIRCLE_PARTS,
    useAbsent: useAbsentInCircle,
    Component: CircleOfDoom,
  },
  {
    id: 'laps-driven',
    name: 'Laps',
    subject: 'Laps',
    least: { width: 350, height: 110 },
    about: 'Every lap of the driver, newest first.',
    terms: LAPS_DRIVEN_TERMS,
    needs: 'A lap by the driver. The fuel and the tyres need telemetry.',
    see: ['live-lap-times', 'live-running-lap'],
    parts: lapParts(race),
    leastWith: leastTable(lapParts(race), 110),
    useAbsent: useAbsentLapColumns,
    missing: ({ laps }) => (laps.length === 0 ? 'No laps yet' : null),
    Component: LapsDriven,
  },
  {
    id: 'lap-times',
    name: 'Lap times',
    subject: 'Laps',
    least: { width: 280, height: 150 },
    about: 'The laps of the driver and the cars around.',
    terms: LAP_TIME_TERMS,
    see: ['live-laps-driven', 'live-best-sectors'],
    Component: LapTimes,
  },
  {
    id: 'positions',
    name: 'Positions',
    subject: 'Race',
    least: { width: 280, height: 170 },
    about: 'The place of every car, lap by lap.',
    terms: POSITION_TERMS,
    see: ['live-happenings', 'live-gaps'],
    ...onlyInRace,
    Component: Positions,
  },
  {
    id: 'happenings',
    name: 'What happened',
    subject: 'Race',
    least: { width: 300, height: 120 },
    about: 'Stops, yellow sectors, penalties, retirements and changes of place, newest first.',
    terms: HAPPENING_TERMS,
    see: ['live-board-warnings', 'live-circle-of-doom'],
    parts: [...HAPPENINGS, ...race.happenings],
    useAbsent: useAbsentHappenings,
    Component: Happenings,
  },
  {
    id: 'best-sectors',
    name: 'Best sectors',
    subject: 'Laps',
    least: { width: 360, height: 120 },
    about: 'The best sectors of everybody, and the lap they would make together.',
    terms: SECTOR_TERMS,
    see: ['live-timing', 'live-lap-times'],
    parts: SECTOR_PARTS,
    leastWith: leastTable(SECTOR_PARTS, 120),
    Component: BestSectors,
  },
  {
    id: 'board-warnings',
    name: 'Flags and warnings',
    subject: 'Pit board',
    least: { width: 220, height: 110 },
    about: 'Yellow sectors and everything else that is out of the ordinary, in large letters.',
    terms: BOARD_TERMS,
    see: ['pit-board', 'live-figures', 'live-happenings'],
    parts: boardParts(race),
    useAbsent: useAbsentWarnings,
    Component: BoardWarnings,
  },
  {
    ...BOARD,
    id: 'board-position',
    name: 'Position',
    about: 'The position of the driver, as large as there is room for.',
    Component: () => (
      <Board>
        <Position />
      </Board>
    ),
  },
  {
    ...BOARD,
    id: 'board-ahead',
    name: 'Car ahead',
    about: 'The gap to the car ahead, as large as there is room for.',
    ...onlyInRace,
    Component: () => (
      <Board>
        <Gap to="ahead" />
      </Board>
    ),
  },
  {
    ...BOARD,
    id: 'board-behind',
    name: 'Car behind',
    about: 'The gap to the car behind, as large as there is room for.',
    ...onlyInRace,
    Component: () => (
      <Board>
        <Gap to="behind" />
      </Board>
    ),
  },
  {
    ...BOARD,
    id: 'board-laps-left',
    name: 'Laps left',
    about: 'The laps left for the driver, as large as there is room for.',
    ...onlyInRace,
    Component: () => (
      <Board>
        <LapsLeft />
      </Board>
    ),
  },
  {
    ...BOARD,
    id: 'board-last-lap',
    name: 'Last lap',
    about: 'The last lap time, as large as there is room for.',
    Component: () => (
      <Board>
        <LastLap />
      </Board>
    ),
  },
  {
    ...BOARD,
    id: 'board-best-lap',
    name: 'Best lap',
    about: 'The best lap time, as large as there is room for.',
    Component: () => (
      <Board>
        <BestLap />
      </Board>
    ),
  },
];

const idsOf = (rows: readonly TraceRow[]) => rows.map(({ key }) => key);

/** One row by itself. */
const ROW = { least: { width: 220, height: 90 }, ...ofTelemetry };
const RUNNING = { ...ROW, subject: 'Lap in progress' };
const RECENT = { ...ROW, subject: `Last ${RECENT_SECONDS} seconds` };

/** All charts for a live session, with those that follow from what a simulator records. */
export function liveCharts(sim: SimDefinition): readonly Chart<RaceSession>[] {
  const { rows, recent } = sim.laps;

  return [
    ...raceCharts(sim),
    {
      ...RECENT,
      id: 'recent',
      name: recent.name,
      least: { width: 220, height: 170 },
      about: `The last ${RECENT_SECONDS} seconds against the lap before.`,
      terms: RECENT_TERMS,
      see: ['live-running-lap', 'traces'],
      parts: traceParts(rows),
      usual: () => recent.rows,
      leastWith: (show) => ({ width: 220, height: 50 + 60 * show.length }),
      Component: RecentRows,
    },
    ...rows.map((row) => ({
      ...RECENT,
      guide: 'live-recent',
      id: `recent-${row.key}`,
      name: `${row.name}, last ${RECENT_SECONDS} s`,
      about: row.about,
      Component: () => <RecentRows show={[row.key]} />,
    })),
    {
      ...RUNNING,
      guide: 'live-running-lap',
      id: 'running-lap-delta',
      name: 'Time lost',
      about: 'How far the lap is behind the best one.',
      Component: () => <LiveLap show={['delta']} />,
    },
    ...rows.map((row) => ({
      ...RUNNING,
      guide: 'live-running-lap',
      id: `running-lap-${row.key}`,
      name: row.name,
      about: row.about,
      Component: () => <LiveLap show={[row.key]} />,
    })),
    ...sim.race.charts,
  ];
}
