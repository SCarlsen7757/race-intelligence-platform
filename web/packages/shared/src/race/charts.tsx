import { Term, Terms } from '../guide/Terms';
import type { TraceRow } from '../compare/simLaps';
import type { Chart } from '../layout/catalogue';
import { leastTable } from '../layout/parts';
import { useSim, type SimDefinition } from '../sim/sim';
import { Board, boardParts, BoardWarnings } from './Board';
import { CIRCLE_PARTS, CircleOfDoom, useAbsentInCircle } from './CircleOfDoom';
import { ClassMark } from './ClassMark';
import { ComputerMark } from './ComputerMark';
import { BestSectors, SECTOR_PARTS } from './BestSectors';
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
import { needsCollector } from './needsCollector';
import type { RaceSession } from './session';
import { TIMING_PARTS, TimingTable, useAbsentColumns, usualColumns } from './TimingTable';

const onlyInRace = ({ isRace }: RaceSession) => (isRace ? null : 'Only in a race');

/** One figure by itself. */
export const BOARD = { subject: 'Pit board', least: { width: 150, height: 150 } };

/** The live charts that every simulator has, with its parts in them. */
const raceCharts = ({ laps: { rows }, race }: SimDefinition): readonly Chart<RaceSession>[] => [
  {
    id: 'timing',
    name: 'Timing',
    subject: 'Race',
    least: { width: 350, height: 120 },
    about: 'Every car, with its gaps and lap times.',
    Terms: TimingTerms,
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
    Terms: FigureTerms,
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
    Terms: LapTerms,
    parts: lapRowParts(rows),
    usual: () => ['delta', ...idsOf(rows.filter(({ raceHeight }) => raceHeight !== undefined))],
    leastWith: (show) => ({ width: 400, height: 50 + 50 * show.length }),
    missing: needsCollector,
    Component: LiveLap,
  },
  {
    id: 'gaps',
    name: 'Gaps',
    subject: 'Race',
    least: { width: 280, height: 150 },
    about: 'How far the cars around the driver have been over the last ten laps.',
    Terms: GapTerms,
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
    Terms: CircleTerms,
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
    Terms: LapsDrivenTerms,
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
    Terms: LapTimeTerms,
    Component: LapTimes,
  },
  {
    id: 'positions',
    name: 'Positions',
    subject: 'Race',
    least: { width: 280, height: 170 },
    about: 'The place of every car, lap by lap.',
    Terms: PositionTerms,
    missing: onlyInRace,
    Component: Positions,
  },
  {
    id: 'happenings',
    name: 'What happened',
    subject: 'Race',
    least: { width: 300, height: 120 },
    about: 'Stops, yellow sectors, penalties, retirements and changes of place, newest first.',
    Terms: HappeningTerms,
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
    Terms: SectorTerms,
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
    Terms: BoardTerms,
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
    missing: onlyInRace,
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
    missing: onlyInRace,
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
    missing: onlyInRace,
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
const ROW = { least: { width: 220, height: 90 }, missing: needsCollector };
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
      Terms: RecentTerms,
      parts: traceParts(rows),
      usual: () => recent.rows,
      leastWith: (show) => ({ width: 220, height: 50 + 60 * show.length }),
      Component: RecentRows,
    },
    ...rows.map((row) => ({
      ...RECENT,
      id: `recent-${row.key}`,
      name: `${row.name}, last ${RECENT_SECONDS} s`,
      about: row.about,
      Component: () => <RecentRows show={[row.key]} />,
    })),
    {
      ...RUNNING,
      id: 'running-lap-delta',
      name: 'Time lost',
      about: 'How far the lap is behind the best one.',
      Component: () => <LiveLap show={['delta']} />,
    },
    ...rows.map((row) => ({
      ...RUNNING,
      id: `running-lap-${row.key}`,
      name: row.name,
      about: row.about,
      Component: () => <LiveLap show={[row.key]} />,
    })),
    ...sim.race.charts,
  ];
}

function TimingTerms() {
  return (
    <Terms>
      <Term name={<b>Bold name</b>}>
        The driver runs a collector, so there is telemetry, fuel and more.
      </Term>
      <Term name={<ComputerMark />}>The game drives the car, and not a player.</Term>
      <Term
        name={
          <>
            <ClassMark index={0} />
            <ClassMark index={1} />
            <ClassMark index={2} />
            <ClassMark index={3} />
          </>
        }
        label="Shapes"
      >
        The class of a car, with the position in it. Not shown when all are in the same one.
      </Term>
      <Term name="Leader">
        Seconds since the leader was where the car is now, or the whole laps it is behind.
      </Term>
      <Term name="Interval">The same to the car in front. The simulator reports this one.</Term>
      <Term name="Stops">
        When the chart is wide enough. Done means that the stop everybody has to make is made.
      </Term>
      <Term name={<s>1:16.138</s>} label="Struck through">
        The lap did not count.
      </Term>
      <Term name="S1, S2, S3">
        In practice and qualifying, when the chart is wide enough: the sectors of the lap being
        driven, and of the last lap until the first one is there.
      </Term>
    </Terms>
  );
}

function FigureTerms() {
  const { figures, warnings } = useSim().race;
  return (
    <Terms>
      <Term name="Closer, further">
        How much the gap has changed over the driver&apos;s last lap.
      </Term>
      <Term name="Level on lap 14">
        When the gap is gone if it keeps getting smaller like on the last lap. Only shown when that
        is before the end.
      </Term>
      <Term name="Laps left">
        With the lap in progress. A car that has been lapped drives fewer than the leader. An
        estimate when the race ends on the clock: the time left at the leader&apos;s recent pace.
      </Term>
      {[...figures, ...warnings].map(({ id, name, about }) => (
        <Term key={id} name={name}>
          {about}
        </Term>
      ))}
    </Terms>
  );
}

function LapTerms() {
  return (
    <Terms>
      <Term name={<span className="lap-picker__line" />} label="Solid line">
        The lap in progress.
      </Term>
      <Term
        name={<span className="lap-picker__line lap-picker__line--reference" />}
        label="Dashed line"
      >
        The best valid lap seen since this page was opened, so it takes a whole lap to get one. It
        is kept while you look at another driver.
      </Term>
      <Term name="Time lost" unit="s">
        How far the lap is behind the best one. Missing on a lap that was joined part-way.
      </Term>
    </Terms>
  );
}

function RecentTerms() {
  return (
    <Terms>
      <Term name={<span className="lap-picker__line" />} label="Solid line">
        What the driver has just done, with now at the right edge. There is a line for each second.
      </Term>
      <Term
        name={<span className="lap-picker__line lap-picker__line--reference" />}
        label="Dashed line"
      >
        What the driver did at the same places on the lap before, valid or not. Brakes that start to
        the right of it are later than last time.
      </Term>
    </Terms>
  );
}

function GapTerms() {
  return (
    <Terms>
      <Term name="Lines">
        The two cars ahead, above zero, and the two behind, below it, over the last ten laps. A line
        always belongs to the same car, also when it has changed position.
      </Term>
    </Terms>
  );
}

function LapTimeTerms() {
  return (
    <Terms>
      <Term name="Lines">
        The driver in white, and the two cars of the same class on each side. Faster is lower.
      </Term>
      <Term name="Gap in a line">
        A lap that was more than 6 % slower than that car&apos;s best one, such as one with a stop.
      </Term>
    </Terms>
  );
}

function PositionTerms() {
  return (
    <Terms>
      <Term name="Lines">
        One for each car, with the driver in white. They begin at the start, or when this page was
        opened.
      </Term>
      <Term name="Squares">Laps on which the car was in the pits.</Term>
    </Terms>
  );
}

function SectorTerms() {
  return (
    <Terms>
      <Term name="S1, S2, S3">
        From the best lap, and from every valid lap that ended while this page was open.
      </Term>
      <Term name="Together">The lap time if all three had been in the same lap.</Term>
    </Terms>
  );
}

function HappeningTerms() {
  return (
    <Terms>
      <Term name="Whose">
        Stops, penalties and retirements are of everybody. Changes of place are only of the chosen
        driver, from line to line.
      </Term>
      <Term name="Lap">The lap of that car, or of the leader when it is about everybody.</Term>
      <Term name="From when">Only what has happened since this page was opened is known.</Term>
    </Terms>
  );
}

function BoardTerms() {
  return (
    <Terms>
      <Term name="Pit board">
        This and the key figures, large enough to be read from across the room. Each number is a
        chart of its own and grows with its place.
      </Term>
      <Term name="Yellow S2">
        Sector 2 is under yellow. It turns green for three seconds when it clears.
      </Term>
    </Terms>
  );
}

function CircleTerms() {
  return (
    <Terms>
      <Term name="Circle">
        The field round the lap, clockwise from the start line at the top. The same distance is the
        same time anywhere on it.
      </Term>
      <Term name="By distance">
        Nobody has been seen for a whole lap yet, so the circle is by metres instead.
      </Term>
      <Term name="Yellow S2">
        Sector 2 is under yellow, and so is that part of the circle. Both are green for three
        seconds when it clears.
      </Term>
      <Term name="Labels">
        The driver, and how many seconds that car is behind yours on the track. A car just in front
        is therefore almost a lap behind. With an L, it is that many laps down. Click on one to
        choose that driver, or go round them with the arrow keys and press Enter.
      </Term>
      <Term name="Filled, or only a border">
        A driver with a filled label sends telemetry. The colour is the class. The chosen one is
        always white.
      </Term>
      <Term name="Inside the circle">Cars in the pits. Bold sends telemetry.</Term>
      <Term name="Dashed label, white mark">
        Where the driver comes out after stopping now, and one second to each side.
      </Term>
      <Term name="Lost in a stop">
        What a stop costs against driving on. Measured from the laps in and out of cars of the same
        class, or of any class until one has stopped. The middle one counts, so type a number when
        your stop will be longer or shorter than most. Only stops since this page was opened are
        measured, without drive-throughs and stops while everybody was slow. A typed number is used
        until it is taken away.
      </Term>
      <Term name="P7, 1.2 s shorter stop">
        The smallest change to the stop that gives another position. Shown up to 3 s.
      </Term>
      <Term name="Behind the cars now in the pits">
        The position if they all come out in front.
      </Term>
    </Terms>
  );
}

function LapsDrivenTerms() {
  const { lapColumns } = useSim().race;
  return (
    <Terms>
      <Term name="Pace">
        How far each lap is behind the best one, up to 4 %. Laps with a stop and laps that are not
        valid are not drawn.
      </Term>
      {lapColumns.map(({ id, name, about }) => (
        <Term key={id} name={name}>
          {about}
        </Term>
      ))}
      <Term name="White line">The last stop. The laps below it are before it.</Term>
    </Terms>
  );
}
