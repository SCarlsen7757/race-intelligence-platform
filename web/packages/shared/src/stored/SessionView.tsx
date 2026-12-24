import { useCallback, useMemo, type ReactNode } from 'react';
import { CompareView } from '../compare/CompareView';
import type { CompareChange, CompareSearch } from '../compare/comparison';
import { CornerView } from '../compare/CornerView';
import { sampledCharts } from '../compare/sampledCharts';
import { SampledView } from '../compare/SampledView';
import type { StoredSessionData } from '../compare/storedSession';
import {
  useComparedLaps,
  useOwnLaps,
  type ComparedLaps,
  type OwnLaps,
} from '../compare/useComparedLaps';
import type { CarTiming } from '../history/contracts';
import { chartsFor } from '../layout/catalogue';
import { LayoutView } from '../layout/LayoutView';
import { chartsOf } from '../layout/pane';
import type { ReadyTab } from '../layout/TabStore';
import { TabRow } from '../layout/TabRow';
import { leastOf, useLayout, useStacked, type TabSearch } from '../layout/useLayout';
import { DriverPicker } from '../race/DriverPicker';
import { carClasses, shortNames } from '../race/names';
import { ReplayButton } from '../replay/ReplayButton';
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim, type SimDefinition } from '../sim/sim';
import { Page } from '../ui/Page';
import { NOT_SAVED, PACE_TAB, RACE_TAB, STORED_CHARTS } from './charts';
import { hasTelemetry, ownTiming, raceReport } from './raceReport';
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
const HISTOGRAMS = 'histograms';
const SCATTER = 'scatter';

/** The tabs that come with the dashboard, for a race or for anything else. */
function readyTabs({ laps, stored }: SimDefinition, isRace: boolean): readonly ReadyTab[] {
  const { distributions, relations } = laps;

  return [
    LAPS_TAB,
    CORNERS_TAB,
    ...(distributions.charts.length === 0
      ? []
      : [{ id: HISTOGRAMS, name: 'Histograms', pane: distributions.pane }]),
    ...(relations.charts.length === 0
      ? []
      : [{ id: SCATTER, name: 'Scatter', pane: relations.pane }]),
    ...(isRace ? [RACE_TAB] : []),
    PACE_TAB,
    ...stored.tabs,
  ];
}

/** One stored session: its laps against each other, and how it went for everybody. */
export function SessionView(props: SessionViewProps) {
  const sim = useSim();
  const { session, laps, sampledLapNumbers, search, onSearch } = props;
  const isRace = session.sessionType === sim.raceSessionType;
  const layout = useLayout('stored', readyTabs(sim, isRace));
  const least = useMemo(
    () =>
      leastOf(
        new Map(
          [...STORED_CHARTS, ...sampledCharts(sim), ...sim.stored.charts].map((chart) => [
            chart.id,
            chart,
          ]),
        ),
      ),
    [sim],
  );
  const stacked = useStacked(layout, least);
  const ofSim = sim.stored.tabs.some(({ id }) => id === layout.tab.id);
  const corners = layout.tab.id === CORNERS_TAB.id;
  const sampled = [HISTOGRAMS, SCATTER].includes(layout.tab.id);
  const comparing = corners || sampled || layout.tab.id === LAPS_TAB.id;
  const own = useOwnLaps(props);
  const { cars, retry } = useStoredTiming(session.sessionId, !comparing && !ofSim);

  const lap = chosenLap(sampledLapNumbers, laps, search.lap);
  const onLap = useCallback(
    (number: number) => {
      if (sampledLapNumbers.includes(number)) {
        onSearch({ lap: number });
      }
    },
    [sampledLapNumbers, onSearch],
  );

  const { recordingId } = session;
  const driverName = session.playerName ?? session.driverName ?? 'Unknown driver';
  const known = useMemo(
    () =>
      cars === null || cars === 'failed'
        ? null
        : describe(
            cars.length > 0 ? cars : [ownTiming({ recordingId, name: driverName }, laps)],
            isRace,
          ),
    [cars, isRace, recordingId, driverName, laps],
  );
  const race: StoredRace | null = known && {
    ...known,
    timing: cars !== null && cars.length > 0,
    driver:
      known.cars.find(({ entryNumber }) => entryNumber === search.driver) ??
      known.cars.find(({ recordingIds }) => recordingIds.includes(recordingId)) ??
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
      guide={comparing ? 'compare' : ofSim ? 'stored-car' : 'stored-race'}
      links={sampledLapNumbers.length > 0 && <ReplayButton recordingId={session.recordingId} />}
      fill={(!comparing || sampled) && !stacked}
      row={
        <TabRow layout={layout} canEdit={false}>
          {ofSim && lap !== null && <LapChooser laps={sampledLapNumbers} lap={lap} onLap={onLap} />}
          {!comparing && !ofSim && race !== null && race.cars.length > 1 && (
            <DriverPicker
              rows={race.cars.map((car) => ({
                driverKey: car.key,
                displayName: car.displayName,
                tier: hasTelemetry(car) ? 'Self' : 'Observed',
              }))}
              selected={race.driver.key}
              onSelect={race.select}
            />
          )}
        </TabRow>
      }
    >
      {(comparing || ofSim) && lap === null ? (
        <p className="compare__state">No telemetry stored</p>
      ) : comparing ? (
        <Compared {...props} own={own} onlyCorners={sampled}>
          {(compared) =>
            corners ? (
              <CornerView
                compared={compared}
                onOpen={(change) => onSearch({ ...change, tab: LAPS_TAB.id })}
              />
            ) : sampled ? (
              <SampledView
                session={session}
                compared={compared}
                search={search}
                shown={chartsOf(layout.tab.pane).map(({ chart }) => chart)}
                onSearch={onSearch}
              >
                <LayoutView
                  layout={layout}
                  charts={chartsFor(sampledCharts(sim), null)}
                  stacked={stacked}
                />
              </SampledView>
            ) : (
              <CompareView
                session={session}
                compared={compared}
                search={search}
                onSearch={onSearch}
              />
            )
          }
        </Compared>
      ) : ofSim ? (
        <sim.stored.Frame data={props} lap={lap!} onLap={onLap}>
          <LayoutView
            layout={layout}
            charts={chartsFor(sim.stored.charts, props)}
            stacked={stacked}
          />
        </sim.stored.Frame>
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

/** The one in the address, or else the last that was finished. Null without any telemetry. */
function chosenLap(
  sampled: readonly number[],
  finished: StoredSessionData['laps'],
  wanted: number | undefined,
): number | null {
  if (wanted !== undefined && sampled.includes(wanted)) {
    return wanted;
  }

  const last = finished.findLast(({ lapNumber }) => sampled.includes(lapNumber));
  return last?.lapNumber ?? sampled.at(-1) ?? null;
}

function LapChooser({
  laps,
  lap,
  onLap,
}: {
  laps: readonly number[];
  lap: number;
  onLap: (lap: number) => void;
}) {
  return (
    <label className="driver-picker">
      <span>Lap</span>
      <select value={lap} onChange={(event) => onLap(Number(event.target.value))}>
        {laps.map((number) => (
          <option key={number} value={number}>
            {number}
          </option>
        ))}
      </select>
    </label>
  );
}

/** The laps that are compared. They are only loaded while a tab is about them. */
function Compared({
  children,
  own,
  onlyCorners,
  ...props
}: SessionViewProps & {
  own: OwnLaps;
  onlyCorners: boolean;
  children: (compared: ComparedLaps) => ReactNode;
}) {
  return children(useComparedLaps(props, own, props.search, onlyCorners));
}

/** What the charts share, whoever is chosen. */
function describe(
  cars: readonly CarTiming[],
  isRace: boolean,
): Omit<StoredRace, 'driver' | 'select' | 'timing'> {
  const reports = raceReport(cars, isRace);
  const field = reports.map(({ key, displayName, simCarClassId = null }) => ({
    driverKey: key,
    displayName,
    simCarClassId,
  }));

  return { isRace, cars: reports, names: shortNames(field), classes: carClasses(field) };
}
