import { Term, Terms } from '../guide/Terms';
import type { Chart } from '../layout/catalogue';
import { useSim, type SimDefinition } from '../sim/sim';
import { CircleOfDoom } from './CircleOfDoom';
import { ClassMark } from './ClassMark';
import { GapChart } from './GapChart';
import { KeyFigures } from './KeyFigures';
import { LapsDriven } from './LapsDriven';
import { LiveLap, LiveRows } from './LiveLap';
import { RecentRows } from './RecentRows';
import { RECENT_SECONDS } from './recent';
import type { RaceSession } from './session';
import { TimingTable } from './TimingTable';

const needsCollector = ({ telemetry }: RaceSession) =>
  telemetry ? null : 'Needs a driver with a collector';

/** The live charts that every simulator has. */
export const RACE_CHARTS: readonly Chart<RaceSession>[] = [
  {
    id: 'timing',
    name: 'Timing',
    subject: 'Race',
    least: { width: 380, height: 160 },
    about: 'Every car, with its gaps and lap times.',
    Terms: TimingTerms,
    Component: TimingTable,
  },
  {
    id: 'figures',
    name: 'Key figures',
    subject: 'Race',
    least: { width: 340, height: 150 },
    about: 'Position, gaps, laps left and fuel, and what is out of the ordinary.',
    Terms: FigureTerms,
    Component: KeyFigures,
  },
  {
    id: 'running-lap',
    name: 'Lap in progress',
    subject: 'Lap in progress',
    least: { width: 400, height: 250 },
    about: 'The lap being driven over the best one. Each of its rows is also a chart of its own.',
    Terms: LapTerms,
    missing: needsCollector,
    Component: LiveLap,
  },
  {
    id: 'gaps',
    name: 'Gaps',
    subject: 'Race',
    least: { width: 300, height: 150 },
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
    Component: CircleOfDoom,
  },
  {
    id: 'laps-driven',
    name: 'Laps',
    subject: 'Laps',
    least: { width: 360, height: 120 },
    about: 'Every lap of the driver, newest first.',
    Terms: LapsDrivenTerms,
    missing: ({ laps }) => (laps.length === 0 ? 'No laps yet' : null),
    Component: LapsDriven,
  },
];

/** One row by itself. */
const ROW = { least: { width: 260, height: 90 }, missing: needsCollector };
const RUNNING = { ...ROW, subject: 'Lap in progress' };
const RECENT = { ...ROW, subject: `Last ${RECENT_SECONDS} seconds` };

/** All charts for a live session, with those that follow from what a simulator records. */
export function liveCharts({ laps }: SimDefinition): readonly Chart<RaceSession>[] {
  const { rows, recent } = laps;
  const followed = rows.filter(({ key }) => recent.rows.includes(key));

  return [
    ...RACE_CHARTS,
    {
      ...RECENT,
      id: 'recent',
      name: recent.name,
      least: { width: 260, height: 150 },
      about: `The last ${RECENT_SECONDS} seconds against the lap before.`,
      Terms: RecentTerms,
      Component: () => <RecentRows rows={followed} />,
    },
    ...rows.map((row) => ({
      ...RECENT,
      id: `recent-${row.key}`,
      name: `${row.name}, last ${RECENT_SECONDS} s`,
      about: row.about,
      Component: () => <RecentRows rows={[row]} />,
    })),
    {
      ...RUNNING,
      id: 'running-lap-delta',
      name: 'Time lost',
      about: 'How far the lap is behind the best one.',
      Component: () => <LiveRows delta rows={[]} />,
    },
    ...rows.map((row) => ({
      ...RUNNING,
      id: `running-lap-${row.key}`,
      name: row.name,
      about: row.about,
      Component: () => <LiveRows rows={[row]} />,
    })),
  ];
}

function TimingTerms() {
  return (
    <Terms>
      <Term name={<b>Bold name</b>}>
        The driver runs a collector, so there is telemetry, fuel and more.
      </Term>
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
    </Terms>
  );
}

function FigureTerms() {
  const { about: explained } = useSim().race;
  return (
    <Terms>
      <Term name="Closer, further">
        How much the gap has changed over the driver&apos;s last lap.
      </Term>
      <Term name="Laps left">
        With the lap in progress. A car that has been lapped drives fewer than the leader. An
        estimate when the race ends on the clock: the time left at the leader&apos;s recent pace.
      </Term>
      {explained.map(({ name, about }) => (
        <Term key={name} name={name}>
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
        Sector 2 is under yellow, and so is that part of the circle. It flashes green for three
        seconds when it clears.
      </Term>
      <Term name="Labels">
        The driver, and how many seconds that car is behind yours on the track. A car just in front
        is therefore almost a lap behind. With an L, it is that many laps down. Filled labels are
        cars in your class.
      </Term>
      <Term name="Inside the circle">Cars in the pits.</Term>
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
      {lapColumns.map(({ name, about }) => (
        <Term key={name} name={name}>
          {about}
        </Term>
      ))}
      <Term name="White line">The last stop. The laps below it are before it.</Term>
    </Terms>
  );
}
