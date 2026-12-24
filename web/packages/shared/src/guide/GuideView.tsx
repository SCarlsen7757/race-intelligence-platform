import { Fragment } from 'react';
import { TIME } from '../compare/Measures';
import { liveCharts } from '../race/charts';
import { useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import { Term, Terms } from './Terms';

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
          <a href="#layout">Tabs and layout</a>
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
                {row.alone === true && ' A chart for the live screens.'}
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
              Shows that driver on the rest of the screen. Any driver can be chosen, also from the
              list beside the tabs. It is the same driver on all of them.
            </Term>
            <Term name="No new timing">
              No collector has sent anything for three seconds. What is on the screen is old, and
              dimmed.
            </Term>
          </Terms>

          {liveCharts(sim).map(
            ({ id, name, about, Terms: Explained }) =>
              // The rest are single rows of these, or rows of Laps.
              Explained !== undefined && (
                <Fragment key={id}>
                  <h3>{name}</h3>
                  <p>{about}</p>
                  <Explained />
                </Fragment>
              ),
          )}
        </section>

        <section id="layout">
          <h2>Tabs and layout</h2>
          <Terms>
            <Term name="Tabs">
              Each has charts of its own. Which one is on screen is in the address, so two windows
              can show different ones.
            </Term>
            <Term name="Edit">
              The charts can only be moved while this is on. Every change is saved at once in this
              browser, and Undo takes it back.
            </Term>
            <Term name="Lines between charts">
              Drag one to give more room to one side. With the keyboard, go to it with Tab and use
              the arrow keys.
            </Term>
            <Term name="Moving a chart">
              Drag it by its name. Near the edge of another chart it goes beside that one, and in
              the middle the two change places. On its name, the arrow keys change places too. With
              Shift they put it on that side of what it shares its room with, and pressed again,
              further that way.
            </Term>
            <Term name="Back to the original">
              Undoes everything you have done to a tab that comes with the dashboard. One that you
              have not changed gets new charts by itself.
            </Term>
            <Term name="On a phone">The charts are below each other, and cannot be moved.</Term>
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
