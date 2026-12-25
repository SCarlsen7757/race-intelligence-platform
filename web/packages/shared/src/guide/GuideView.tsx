import { Fragment } from 'react';
import { TIME } from '../compare/Measures';
import type { TraceRow } from '../compare/simLaps';
import type { Chart } from '../layout/catalogue';
import { liveCharts } from '../race/charts';
import { useSim } from '../sim/sim';
import { STORED_CHARTS } from '../stored/charts';
import { Page } from '../ui/Page';
import { Term, Terms } from './Terms';

/** What everything on the other screens means, so that they only have to show the data. */
export function GuideView() {
  const sim = useSim();

  return (
    <Page title="Guide">
      <div className="guide">
        <nav aria-label="Sections">
          <a href="#compare">Comparing laps</a>
          <a href="#stored-race">A stored race</a>
          {sim.stored.charts.length > 0 && <a href="#stored-car">A stored car</a>}
          <a href="#race">Live</a>
          <a href="#layout">Tabs and layout</a>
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
              The reference, which the lap is compared with. It can also be a lap of another driver
              who sent data, or from another session on the same layout.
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
            {sim.laps.singles.map(({ id, name, rows }) => (
              <Term key={id} name={name} unit={rows[0]!.unit}>
                {rows[0]!.about}
              </Term>
            ))}
          </Terms>
          <p>These sets show several together, under the time lost:</p>
          <Terms>
            {sim.laps.sets.map(({ id, name, rows }) => (
              <Term key={id} name={name}>
                {[...new Set(rows.map((row) => row.group ?? row.name))].join(', ')}.
              </Term>
            ))}
          </Terms>
          <Terms>
            <Term name="FL, FR, RL, RR">
              Front left, front right, rear left and rear right. The four have the same scale.
            </Term>
            <Term name="Calculated">
              Worked out from other channels, because the game did not report it on one of the laps.
            </Term>
            <Term name="Not recorded">
              Neither lap has it. Sessions from an older collector have fewer channels.
            </Term>
          </Terms>
          <p>
            A gap in a line is missing data. The numbers to the right are at the cursor, or else at
            the end of the marked part.
          </p>

          {sim.laps.map !== undefined && (
            <>
              <h3>Track map</h3>
              <Terms>
                <Term name="Time lost">
                  Yellow and wide is where the lap lost time to the reference, and blue and thin
                  where it won. The stronger the colour, the more.
                </Term>
                {sim.laps.map.colours.map(({ id, name, rows }) => (
                  <Term key={id} name={name}>
                    {explain(sim.laps.rows.filter(({ key }) => rows.includes(key)))}
                  </Term>
                ))}
                <Term name="Numbers">
                  The corners, as on the Corners tab. With a value that jumps, such as the gear,
                  they are that value.
                </Term>
                <Term name="Line across">The start line, with a triangle that shows the way.</Term>
                <Term name="Not recorded">
                  Nobody has driven a timed lap here with a collector that records where the car is.
                  One such lap gives a map to every session on the same layout.
                </Term>
              </Terms>
            </>
          )}

          <h3>The marked part</h3>
          <Terms>
            {[TIME, ...sim.laps.measures].map((measure) => (
              <Term key={measure.name} name={measure.name} unit={measure.unit}>
                {measure.about}
              </Term>
            ))}
          </Terms>

          <h3>Corners</h3>
          <Terms>
            <Term name="Corner">
              From just before the braking until just before the braking for the next one, so the
              straight after a corner belongs to it. They are numbered from the line. A corner
              without braking is part of the one before it. The fastest lap decides where they are.
            </Term>
            <Term name="Line">From the line to the first corner.</Term>
            <Term name="Lap">
              The whole lap by the samples. The first lap of a race counts from where the car
              crosses the line, so it is shorter than its official time.
            </Term>
            <Term name="Best" unit="s">
              The least time in that corner on a valid lap. They are rarely all from the same lap.
            </Term>
            <Term name="Usually" unit="s">
              What the middle one of the valid laps loses to the best. High is a corner where time
              is lost on most laps. It needs three valid laps.
            </Term>
            <Term name="Varies" unit="s">
              How far apart the middle half of the valid laps are. Low with a high loss is the same
              mistake every lap. One bad lap hardly changes either.
            </Term>
            <Term name={<span className="lost">+0.12</span>}>
              What a lap loses to the best in that corner. The stronger the colour, the more, up to
              0.3 s. Choose it to see the two laps there. A grey lap is not valid.
            </Term>
          </Terms>

          {sim.laps.distributions.charts.length > 0 && (
            <>
              <h3>Histograms</h3>
              <Terms>
                <Term name="Height">
                  How much of the time each value came. Filled is the lap, and dashed is the
                  reference. The rarest values, one in 400 at each end, are outside the chart.
                </Term>
                <Term name="Bold number">
                  The middle value of the lap: half of the time it was higher. The grey one is of
                  the reference.
                </Term>
                {sim.laps.distributions.charts.map(
                  ({ id, name, about }) =>
                    about !== undefined && (
                      <Term key={id} name={name}>
                        {about}
                      </Term>
                    ),
                )}
                <Term name="Part">Only one corner, or the part that is marked on the traces.</Term>
              </Terms>
            </>
          )}

          {sim.laps.relations.charts.length > 0 && (
            <>
              <h3>Scatter</h3>
              <Terms>
                <Term name="Dots">
                  Every sample of the lap: one value upwards, and the other across. Those outside
                  the scale are on its edge.
                </Term>
                <Term name="Lines">
                  The middle value along the way. The lap is solid, and the reference is dashed.
                  They are broken where there are too few samples.
                </Term>
                {sim.laps.relations.charts.map(({ id, name, about }) => (
                  <Term key={id} name={name}>
                    {about}
                  </Term>
                ))}
              </Terms>
            </>
          )}

          {(sim.laps.distributions.charts.length > 0 || sim.laps.relations.charts.length > 0) && (
            <>
              <h3>Moments</h3>
              <Terms>
                <Term name="Drag in a chart">
                  Marks the moments with those values: a range in a histogram, or a box in a scatter
                  chart. Up to the edge of a chart, everything beyond it is marked too.
                </Term>
                <Term name="Bright">
                  The marked moments of the lap, in every histogram and scatter chart. On the Laps
                  tab they are bars above the traces, with how long they are together, and an edge
                  along the track map.
                </Term>
                <Term name="Another lap">
                  Shows the same values there, and not the same places on the lap.
                </Term>
                <Term name="Keys">
                  The arrows move a place in the chart, with Shift they mark from it, and with Ctrl
                  they go further. Escape, a click in a chart or Clear removes the marks.
                </Term>
                {sim.laps.conditions.length > 0 && (
                  <Term name="When">
                    Which moments count in the histograms and scatter charts, on both laps.
                  </Term>
                )}
                {sim.laps.conditions.map(({ id, name, about }) => (
                  <Term key={id} name={name}>
                    {about}
                  </Term>
                ))}
              </Terms>
            </>
          )}

          <h3>Mouse and keys</h3>
          <Terms>
            <Term name="Drag">
              Marks a part of the lap, on the traces or the track map. On the traces its edges can
              be dragged too.
            </Term>
            <Term name="Click on a loss">Marks it.</Term>
            <Term name="Double-click, or Enter">
              Zooms in on the marked part, and out again. Escape also zooms out.
            </Term>
            <Term name="Left and right">Move the cursor 10 m. With Ctrl 80 m.</Term>
            <Term name="Shift, left and right">Mark a part from the cursor.</Term>
          </Terms>
          <h3>Export CSV</h3>
          <p>
            Saves both laps with what is on screen as a file for other programs: a line for each
            sample as it was recorded, all along the lap whatever is marked. Each line says when the
            session began and who drove the lap. The driver ID is the one of their account in the
            game, which stays the same when they change their name. The time counts from the first
            sample of the lap. Numbers have a point and are separated by commas, so in Excel open it
            with Data, From Text/CSV.
          </p>

          <p>
            Send the address in the browser to somebody, and they see the same laps, the same part
            and the same moments.
          </p>
        </section>

        <section id="stored-race">
          <h2>A stored race</h2>
          <p>
            The tabs Race and Pace of a stored session. Every lap is counted from line to line, like
            in the live timing.
          </p>
          <Terms>
            <Term name="Click on a driver">
              Shows that driver in the rest of the charts. The address then says who it is, so you
              can send it to somebody.
            </Term>
            <Term name="The other cars were not saved">
              The session is from before their timing was stored. Only the driver&apos;s own lap
              times are there.
            </Term>
          </Terms>
          <Charts charts={STORED_CHARTS} />
        </section>

        {sim.stored.charts.length > 0 && (
          <section id="stored-car">
            <h2>A stored car</h2>
            <p>
              The tab Car of a stored session. It is the car of the driver who is chosen, and most
              of the charts are like the live ones.
            </p>
            <Terms>
              <Term name="Lap">
                The numbers in all of the charts are from the end of this lap. Choose it from the
                list, or click on a lap in a chart. The bar below the lines shows which it is.
              </Term>
              <Term name="—">
                There is no number for that lap. Where the chart has one for each lap, at least half
                of it has to be driven.
              </Term>
              <Term name="Not recorded">
                The car does not report it, or the recording is from before it was saved.
              </Term>
            </Terms>
            <Charts charts={sim.stored.charts} />
          </section>
        )}

        <section id="race">
          <h2>Live</h2>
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

          <Charts charts={liveCharts(sim)} />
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
              browser. Undo takes back the last one, and Cancel all of them since Edit was pressed.
              A tab that you have also changed in another window stays as it is there.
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

/** What the rows look like on the track map. */
function explain(rows: readonly TraceRow[]): string {
  const [first, second] = rows;
  if (first!.fill === true) {
    return `The harder it is pressed, the stronger the colour.${second === undefined ? '' : ` ${first!.name} is wide and ${second.name.toLowerCase()} is thin.`}`;
  }

  return 'The brighter, the higher.';
}

/** Those with something in them to explain. The rest are single rows of these, or of Laps. */
function Charts({
  charts,
}: {
  charts: readonly Pick<Chart<never>, 'id' | 'name' | 'about' | 'Terms'>[];
}) {
  return charts.map(
    ({ id, name, about, Terms: Explained }) =>
      Explained !== undefined && (
        <Fragment key={id}>
          <h3>{name}</h3>
          <p>{about}</p>
          <Explained />
        </Fragment>
      ),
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
