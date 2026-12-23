import type { ReactNode } from 'react';
import { TIME } from '../compare/Measures';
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
          <a href="#live">Live timing</a>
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
            <Term name={<span className="guide__strip" />} label="Coloured strip">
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
            The address in the browser always says which laps and which part are shown. Send it to
            somebody, and they see the same.
          </p>
        </section>

        <section id="live">
          <h2>Live timing</h2>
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
