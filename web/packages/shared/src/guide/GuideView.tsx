import type { ReactNode } from 'react';
import { TIME } from '../compare/Measures';
import { ClassMark } from '../race/ClassMark';
import { useSim } from '../sim/sim';
import { Page } from '../ui/Page';

/** What everything on the other screens means, so that they only have to show the data. */
export function GuideView() {
  const sim = useSim();
  const explained = sim.panels.filter((panel) => panel.about !== undefined);

  return (
    <Page title="Guide">
      <div className="guide">
        <nav aria-label="Sections">
          <a href="#compare">Comparing laps</a>
          <a href="#race">Race</a>
          <a href="#live">Pit wall</a>
          <a href="#sessions">Sessions</a>
        </nav>

        <section id="compare">
          <h2>Comparing laps</h2>
          <Terms>
            <Term name={<span className="lap-picker__line" />} label="Solid line">
              The lap.
            </Term>
            <Term
              name={<span className="lap-picker__line lap-picker__line--reference" />}
              label="Dashed line"
            >
              The reference, which the lap is compared with. It can be from another session on the
              same layout.
            </Term>
            <Term name={<span className="lost">+0.123</span>}>
              Seconds lost to the reference. Always yellow, and with a plus.
            </Term>
            <Term name={<span className="won">{'\u2212'}0.123</span>}>
              Seconds won. Always blue, and with a minus.
            </Term>
            <Term name={<span className="best">1:30.000</span>}>
              The fastest valid lap of the session.
            </Term>
            <Term name={<Strip />} label="Coloured strip">
              One lap from start to finish, against the reference. Yellow is where it lost time and
              blue where it won. The stronger the colour, the more. Empty is about the same.
            </Term>
            <Term name={<span className="guide__loss" />} label="Yellow bar">
              One of the largest losses: up to three, of 0.05 s or more. None goes on into the
              braking for the next corner.
            </Term>
            <Term name="By the samples">
              The recorded samples give another difference than the official lap times do. Shown
              when they are more than 0.02 s apart, and then the traces are not to be trusted to the
              hundredth.
            </Term>
          </Terms>

          <h3>Traces</h3>
          <Terms>
            <Term name="Time lost" unit="s">
              How far the lap is behind the reference at each place. Where the line rises, time is
              lost.
            </Term>
            {sim.laps.rows.map((row) => (
              <Term key={row.key} name={row.name} unit={row.unit}>
                {row.about}
              </Term>
            ))}
          </Terms>
          <p>
            A gap in a line is missing data. The numbers to the right are at the cursor, or else at
            the end of the marked part.
          </p>

          <h3>The marked part</h3>
          <Terms>
            {[TIME, ...sim.laps.measures].map((measure) => (
              <Term key={measure.name} name={measure.name} unit={measure.unit}>
                {measure.about}
              </Term>
            ))}
          </Terms>

          <h3>Mouse and keys</h3>
          <Terms>
            <Term name="Drag">Marks a part of the lap. Its edges can be dragged too.</Term>
            <Term name="Click on a loss">Marks it.</Term>
            <Term name="Double-click, or Enter">
              Zooms in on the marked part, and out again. Escape also zooms out.
            </Term>
            <Term name="Left and right">Move the cursor 10 m. With Ctrl 80 m.</Term>
            <Term name="Shift, left and right">Mark a part from the cursor.</Term>
          </Terms>
          <p>
            Send the address in the browser to somebody, and they see the same laps and the same
            part.
          </p>
        </section>

        <section id="race">
          <h2>Race</h2>
          <Terms>
            <Term name="Click on a driver">
              Shows that driver on the rest of the screen. Any driver can be chosen.
            </Term>
            <Term name="No new timing">
              No collector has sent anything for three seconds. What is on the screen is old, and
              dimmed.
            </Term>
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
            <Term name="Interval">
              The same to the car in front. The simulator reports this one.
            </Term>
            <Term name="Closer, further">
              How much the gap has changed over the driver&apos;s last lap.
            </Term>
            <Term name="Laps left">
              With the lap in progress. A car that has been lapped drives fewer than the leader. An
              estimate when the race ends on the clock: the time left at the leader&apos;s recent
              pace.
            </Term>
            {sim.race.about.map(({ name, about }) => (
              <Term key={name} name={name}>
                {about}
              </Term>
            ))}
          </Terms>

          <h3>Lap in progress</h3>
          <Terms>
            <Term name={<span className="lap-picker__line" />} label="Solid line">
              The lap in progress.
            </Term>
            <Term
              name={<span className="lap-picker__line lap-picker__line--reference" />}
              label="Dashed line"
            >
              The best valid lap seen since this page was opened, so it takes a whole lap to get
              one. It is kept while you look at another driver.
            </Term>
            <Term name="Time lost" unit="s">
              How far the lap is behind the best one. Missing on a lap that was joined part-way.
            </Term>
          </Terms>

          <h3>Gaps</h3>
          <Terms>
            <Term name="Lines">
              The two cars ahead, above zero, and the two behind, below it, over the last ten laps.
              A line always belongs to the same car, also when it has changed position.
            </Term>
          </Terms>

          <h3>Circle of Doom</h3>
          <Terms>
            <Term name="Circle">
              The field round the lap, clockwise from the start line at the top. The same distance
              is the same time anywhere on it.
            </Term>
            <Term name="By distance">
              Nobody has been seen for a whole lap yet, so the circle is by metres instead.
            </Term>
            <Term name="Yellow S2">
              Sector 2 is under yellow, and so is that part of the circle. It flashes green for
              three seconds when it clears.
            </Term>
            <Term name="Labels">
              The driver, and how many seconds that car is behind yours on the track. A car just in
              front is therefore almost a lap behind. With an L, it is that many laps down. Filled
              labels are cars in your class.
            </Term>
            <Term name="Inside the circle">Cars in the pits.</Term>
            <Term name="Dashed label, white mark">
              Where the driver comes out after stopping now, and one second to each side.
            </Term>
            <Term name="Lost in a stop">
              What a stop costs against driving on. Measured from the laps in and out of cars of the
              same class, or of any class until one has stopped. The middle one counts, so type a
              number when your stop will be longer or shorter than most. Only stops since this page
              was opened are measured, without drive-throughs and stops while everybody was slow. A
              typed number is used until it is taken away.
            </Term>
            <Term name="P7, 1.2 s shorter stop">
              The smallest change to the stop that gives another position. Shown up to 3 s.
            </Term>
            <Term name="Behind the cars now in the pits">
              The position if they all come out in front.
            </Term>
          </Terms>

          <h3>Laps</h3>
          <Terms>
            <Term name="Pace">
              How far each lap is behind the best one, up to 4 %. Laps with a stop and laps that are
              not valid are not drawn.
            </Term>
            {sim.race.lapColumns.map(({ name, about }) => (
              <Term key={name} name={name}>
                {about}
              </Term>
            ))}
            <Term name="White line">The last stop. The laps below it are before it.</Term>
          </Terms>
        </section>

        <section id="live">
          <h2>Pit wall</h2>
          <Terms>
            <Term name="Click on a driver">Shows the laps they have driven in this session.</Term>
            <Term name="Telemetry mark">
              The driver runs a collector. Click on it to see the data from the car.
            </Term>
            <Term name="Ring">
              Every car by how far round the lap it is, clockwise from the line at the top. It is
              not the shape of the track.
            </Term>
            {explained.map((panel) => (
              <Term key={panel.id} name={panel.title}>
                {panel.about}
              </Term>
            ))}
          </Terms>
        </section>

        <section id="sessions">
          <h2>Sessions</h2>
          <Terms>
            <Term name="Live now">
              Appears when a driver starts the collector, and closes shortly after the last one has
              left.
            </Term>
            <Term name="Stored">Appears once a collector has uploaded it.</Term>
            <Term name="Replay">
              Plays a stored session on the live screens, up to four times as fast. Everybody who
              watches sees the same moment, and anyone of them can pause it or change the speed. It
              cannot go back. It stops two minutes after the last one has left.
            </Term>
            <Term name="Replay with one car">
              Sessions stored before the timing of everybody was saved only have the driver&apos;s
              own car.
            </Term>
            <Term name="Account not linked to the uploader">
              Driven with a {sim.name} account that does not belong to whoever uploaded the session.
            </Term>
          </Terms>
        </section>
      </div>
    </Page>
  );
}

function Terms({ children }: { children: ReactNode }) {
  return <dl>{children}</dl>;
}

function Term({
  name,
  label,
  unit,
  children,
}: {
  name: ReactNode;
  /** In words, when the name is a picture. */
  label?: string;
  unit?: string;
  children: ReactNode;
}) {
  return (
    <div>
      <dt>
        {name}
        {label !== undefined && <span className="visually-hidden">{label}</span>}
        {unit !== undefined && unit !== '' && <small> {unit}</small>}
      </dt>
      <dd>{children}</dd>
    </div>
  );
}

/** From, to and how strong, in percent of the lap. */
const STRIP = [
  ['lost', 12, 22, 1],
  ['lost', 22, 30, 0.4],
  ['won', 55, 62, 0.5],
  ['won', 62, 68, 1],
] as const;

/** What one lap looks like in the list. */
function Strip() {
  return (
    <svg className="guide__strip" viewBox="0 0 100 10" preserveAspectRatio="none">
      {STRIP.map(([kind, from, to, strength]) => (
        <rect
          key={from}
          className={kind}
          x={from}
          width={to - from}
          height={10}
          fill="currentColor"
          fillOpacity={strength}
        />
      ))}
    </svg>
  );
}
