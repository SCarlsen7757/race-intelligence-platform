import { useState } from 'react';
import type { ShownCharts } from './catalogue';
import { chartsOf } from './pane';
import { ChartBody, Panes } from './Panes';
import type { Layout } from './useLayout';

/** What the tab on screen shows. */
export function LayoutView({
  layout,
  charts,
  stacked,
  stale = false,
}: {
  layout: Layout;
  charts: ShownCharts;
  /** Below each other, for a narrow window. */
  stacked: boolean;
  /** What is on screen was true when the data stopped coming, and is not now. */
  stale?: boolean;
}) {
  return (
    <div className="layout" data-stale={stale} data-stacked={stacked}>
      {stacked ? (
        <Stack key={layout.tab.id} layout={layout} charts={charts} />
      ) : (
        <Panes key={layout.tab.id} layout={layout} charts={charts} />
      )}
    </div>
  );
}

function Stack({ layout: { tab }, charts }: { layout: Layout; charts: ShownCharts }) {
  const phone = tab.pane === tab.ready?.pane ? tab.ready?.phone : undefined;
  const [open, setOpen] = useState(0);
  const always = phone?.always ?? chartsOf(tab.pane).map(({ chart }) => chart);
  const list = (ids: readonly string[]) =>
    ids.map((id, i) => <ChartBody key={i} chart={id} charts={charts} />);

  return (
    <>
      {tab.pane === null && <p className="pane__missing">There are no charts in this tab.</p>}
      {list(always)}
      {phone !== undefined && (
        <>
          <div className="layout__switch">
            {phone.tabs.map(({ name }, i) => (
              <button
                key={name}
                type="button"
                className="button"
                aria-pressed={open === i}
                onClick={() => setOpen(i)}
              >
                {name}
              </button>
            ))}
          </div>
          {list(phone.tabs[open]!.charts)}
        </>
      )}
    </>
  );
}
