import { useMemo } from 'react';
import { CompareView } from '../compare/CompareView';
import type { CompareChange, CompareSearch } from '../compare/comparison';
import { CornerView } from '../compare/CornerView';
import type { StoredSessionData } from '../compare/storedSession';
import { useComparedLaps } from '../compare/useComparedLaps';
import type { CarTiming } from '../history/contracts';
import { chartsFor } from '../layout/catalogue';
import { LayoutView } from '../layout/LayoutView';
import type { ReadyTab } from '../layout/TabStore';
import { TabRow } from '../layout/TabRow';
import { leastOf, useLayout, useStacked, type TabSearch } from '../layout/useLayout';
import { DriverPicker } from '../race/DriverPicker';
import { carClasses, shortNames } from '../race/names';
import { ReplayButton } from '../replay/ReplayButton';
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import { NOT_SAVED, PACE_TAB, RACE_TAB, STORED_CHARTS } from './charts';
import { ownTiming, raceReport } from './raceReport';
import { StoredRaceContext, type StoredRace } from './session';
import { useStoredTiming } from './useStoredTiming';

/** What the address says is on screen. */
export interface SessionSearch extends CompareSearch, TabSearch {
  /** The number of the driver in the timing. */
  readonly driver?: number;
}

export type SessionChange = CompareChange & { readonly driver?: number; readonly tab?: string };

interface SessionViewProps extends StoredSessionData {
  search: SessionSearch;
  /** Changes the address, so that a link shows what is on screen. What is undefined is taken out. */
  onSearch: (change: SessionChange) => void;
}

/** The comparison of laps. Each is a page of its own, and not made of charts that can be moved. */
const LAPS_TAB: ReadyTab = { id: 'laps', name: 'Laps', pane: { chart: 'laps' } };
const CORNERS_TAB: ReadyTab = { id: 'corners', name: 'Corners', pane: { chart: 'corners' } };
const TABS = [LAPS_TAB, CORNERS_TAB, PACE_TAB];
const TABS_OF_RACE = [LAPS_TAB, CORNERS_TAB, RACE_TAB, PACE_TAB];

const least = leastOf(new Map(STORED_CHARTS.map((chart) => [chart.id, chart])));

/** One stored session: its laps against each other, and how it went for everybody. */
export function SessionView(props: SessionViewProps) {
  const sim = useSim();
  const { session, laps, sampledLapNumbers, search, onSearch } = props;
  const isRace = session.sessionType === sim.raceSessionType;
  const layout = useLayout('stored', isRace ? TABS_OF_RACE : TABS);
  const stacked = useStacked(layout, least);
  const corners = layout.tab.id === CORNERS_TAB.id;
  const comparing = corners || layout.tab.id === LAPS_TAB.id;
  const { cars, retry } = useStoredTiming(session.sessionId, !comparing);

  const driverName = session.playerName ?? session.driverName ?? 'Unknown driver';
  const known = useMemo(
    () => (cars === null || cars === 'failed' ? null : describe(cars, isRace, driverName, laps)),
    [cars, isRace, driverName, laps],
  );
  const race: StoredRace | null = known && {
    ...known,
    driver:
      known.cars.find(({ entryNumber }) => entryNumber === search.driver) ??
      known.cars.find(({ isLocal }) => isLocal) ??
      known.cars[0]!,
    select: (key) => onSearch({ driver: Number(key) }),
  };

  return (
    <Page
      title={trackLabel(session.trackName, session.layoutName)}
      details={[
        sessionTypeName(sim, session.sessionType),
        session.carName,
        driverName,
        session.driverMismatch ? 'account not linked to the uploader' : undefined,
      ]
        .filter((part) => part !== undefined)
        .join(', ')}
      guide={comparing ? 'compare' : 'stored-race'}
      links={sampledLapNumbers.length > 0 && <ReplayButton sessionId={session.sessionId} />}
      fill={!comparing && !stacked}
      row={
        <TabRow layout={layout} canEdit={false}>
          {!comparing && race !== null && race.cars.length > 1 && (
            <DriverPicker
              rows={race.cars.map(({ key, displayName, isLocal }) => ({
                driverKey: key,
                displayName,
                tier: isLocal ? 'Self' : 'Observed',
              }))}
              selected={race.driver.key}
              onSelect={race.select}
            />
          )}
        </TabRow>
      }
    >
      {comparing ? (
        sampledLapNumbers.length === 0 ? (
          <p className="compare__state">No telemetry stored</p>
        ) : (
          <OwnLaps {...props} corners={corners} />
        )
      ) : race?.timing === false && layout.tab.id === RACE_TAB.id ? (
        // Once, and not in every pane.
        <p className="race__state">{NOT_SAVED}</p>
      ) : race !== null ? (
        <StoredRaceContext value={race}>
          <LayoutView layout={layout} charts={chartsFor(STORED_CHARTS, race)} stacked={stacked} />
        </StoredRaceContext>
      ) : (
        <div className="race__state" role="status">
          {cars === 'failed' ? (
            <>
              <p>The timing could not be loaded.</p>
              <button type="button" className="button" onClick={retry}>
                Try again
              </button>
            </>
          ) : (
            <p>Loading…</p>
          )}
        </div>
      )}
    </Page>
  );
}

/** The laps of the driver. They are loaded once for both of their tabs. */
function OwnLaps({ corners, ...props }: SessionViewProps & { corners: boolean }) {
  const { session, search, onSearch } = props;
  const compared = useComparedLaps(props, search);

  return corners ? (
    <CornerView
      compared={compared}
      onOpen={(change) => onSearch({ ...change, tab: LAPS_TAB.id })}
    />
  ) : (
    <CompareView session={session} compared={compared} search={search} onSearch={onSearch} />
  );
}

/** What the charts share, whoever is chosen. */
function describe(
  cars: readonly CarTiming[],
  isRace: boolean,
  driverName: string,
  laps: StoredSessionData['laps'],
): Omit<StoredRace, 'driver' | 'select'> {
  const timing = cars.length > 0;
  const reports = raceReport(timing ? cars : [ownTiming(driverName, laps)], isRace);
  const field = reports.map(({ key, displayName, simCarClassId = null }) => ({
    driverKey: key,
    displayName,
    simCarClassId,
  }));

  return { isRace, timing, cars: reports, names: shortNames(field), classes: carClasses(field) };
}
