import { useCallback, useEffect, useMemo, type ReactNode } from 'react';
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
import { driversOf, withOwnNames } from '../history/drivers';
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
import { hasTelemetry, ownTiming, raceReport, withTelemetry } from './raceReport';
import { rememberDriver } from './lastDriver';
import { StoredRaceContext, type StoredRace } from './session';
import { useStoredTiming } from './useStoredTiming';

/** What the address says is on screen. */
export interface SessionSearch extends CompareSearch, TabSearch {
  /** The number of the driver in the timing. */
  readonly driver?: number;
}

export type SessionChange = CompareChange & {
  readonly driver?: number | undefined;
  readonly tab?: string;
};

/** The laps in the address are those of the driver before. */
const NO_LAPS: SessionChange = { lap: undefined, ref: undefined, refSession: undefined };

interface SessionViewProps {
  data: StoredSessionData;
  search: SessionSearch;
  /** Changes the address, so that a link shows what is on screen. What is undefined is taken out. */
  onSearch: (change: SessionChange) => void;
  /** The session has become part of another one, where the driver of this recording has another number. */
  onMoved: (recordingId: string) => Promise<void>;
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

/** One stored session: the laps of a driver against each other, and how it went for everybody. */
export function SessionView({ data, search, onSearch, onMoved }: SessionViewProps) {
  const sim = useSim();
  const { session, entryNumber, driver, laps, sampledLapNumbers } = data;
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
  const own = useOwnLaps(data);
  const { cars: timed, reload } = useStoredTiming(session.sessionId);
  // The session has become one with another between the two answers, and its cars got other numbers.
  const moved = driver?.recordings.find(
    ({ recordingId }) =>
      timed !== null &&
      timed !== 'failed' &&
      timed.some(
        (car) => car.recordingIds.includes(recordingId) && car.entryNumber !== entryNumber,
      ),
  )?.recordingId;
  const cars = moved === undefined ? timed : null;

  const lap = chosenLap(sampledLapNumbers, laps, search.lap);
  const onLap = useCallback(
    (number: number) => {
      if (sampledLapNumbers.includes(number)) {
        onSearch({ lap: number });
      }
    },
    [sampledLapNumbers, onSearch],
  );

  const everybody = useMemo(
    () =>
      cars === null || cars === 'failed' || cars.length === 0
        ? null
        : describe(withTelemetry(cars, session), isRace),
    [cars, session, isRace],
  );
  const alone = useMemo(
    () =>
      describe(
        [
          ownTiming(
            {
              entryNumber,
              recordingIds: driver?.recordings.map(({ recordingId }) => recordingId) ?? [],
              driverId: driver?.driverId ?? '',
              displayName: driver?.name ?? 'Unknown driver',
            },
            laps,
          ),
        ],
        isRace,
      ),
    [entryNumber, driver, laps, isRace],
  );
  useEffect(() => {
    if (moved !== undefined) {
      // Either of the two can be the older one. Not at the same time, or each could interrupt the other.
      void onMoved(moved).then(reload);
    }
    // Also when the answer is another one that does not agree either.
  }, [moved, data, timed, onMoved, reload]);
  // Somebody who is not in the session leaves nothing to show.
  const isNobody =
    search.driver !== undefined &&
    driver === null &&
    cars !== null &&
    cars !== 'failed' &&
    !cars.some((car) => car.entryNumber === entryNumber);
  useEffect(() => {
    if (isNobody) {
      onSearch({ driver: undefined });
    }
  }, [isNobody, onSearch]);
  const known = everybody ?? (cars === null || cars === 'failed' ? null : alone);
  const selected = String(entryNumber);
  // Those who sent data are known at once.
  const rows = useMemo(
    () =>
      everybody?.cars.map((car) => ({
        driverKey: car.key,
        displayName: car.displayName,
        tier: hasTelemetry(car) ? ('Self' as const) : ('Observed' as const),
      })) ??
      driversOf(session).map(({ entryNumber, displayName, hasTelemetry: sampled }) => ({
        driverKey: String(entryNumber),
        displayName,
        tier: sampled ? ('Self' as const) : ('Observed' as const),
      })),
    [everybody, session],
  );
  const name = rows.find(({ driverKey }) => driverKey === selected)?.displayName;
  const select = (key: string) => {
    const chosen = Number(key);
    const recorder = driversOf(session).find(({ entryNumber }) => entryNumber === chosen);
    if (recorder !== undefined) {
      rememberDriver(recorder);
    }
    onSearch({ ...NO_LAPS, driver: chosen });
  };
  const race: StoredRace | null = known && {
    ...known,
    timing: everybody !== null,
    driver: known.cars.find(({ key }) => key === selected) ?? known.cars[0]!,
    select,
  };
  const canReplay = session.recordings.some((recording) => recording.hasTelemetry);

  return (
    <Page
      title={trackLabel(session.trackName, session.layoutName)}
      details={[
        sessionTypeName(sim, session.sessionType),
        driver?.carName,
        name,
        driver?.driverMismatch ? 'account not linked to the uploader' : undefined,
      ]
        .filter((part) => part !== undefined)
        .join(', ')}
      guide={guideOf(layout.tab.id, ofSim)}
      links={canReplay && <ReplayButton sessionId={session.sessionId} driver={entryNumber} />}
      fill={(!comparing || sampled) && !stacked}
      row={
        <TabRow layout={layout} canEdit={false}>
          {(rows.length > 1 || name === undefined) && (
            <DriverPicker
              rows={rows}
              selected={selected}
              onSelect={select}
              missing={cars === null ? 'Loading…' : 'Unknown driver'}
            />
          )}
          {ofSim && lap !== null && <LapChooser laps={sampledLapNumbers} lap={lap} onLap={onLap} />}
        </TabRow>
      }
    >
      {(comparing || ofSim) && lap === null ? (
        <p className="compare__state">No telemetry stored</p>
      ) : comparing ? (
        <Compared key={selected} data={data} search={search} own={own} onlyCorners={sampled}>
          {(compared) =>
            corners ? (
              <CornerView
                compared={compared}
                onOpen={(change) => onSearch({ ...change, tab: LAPS_TAB.id })}
              />
            ) : sampled ? (
              <SampledView
                data={data}
                compared={compared}
                search={search}
                shown={chartsOf(layout.tab.pane).map(({ chart }) => chart)}
                onSearch={onSearch}
              >
                <LayoutView
                  layout={layout}
                  charts={chartsFor(sampledCharts(sim), null, 'stored')}
                  stacked={stacked}
                />
              </SampledView>
            ) : (
              <CompareView data={data} compared={compared} search={search} onSearch={onSearch} />
            )
          }
        </Compared>
      ) : ofSim ? (
        <sim.stored.Frame data={data} lap={lap!} onLap={onLap}>
          <LayoutView
            layout={layout}
            charts={chartsFor(sim.stored.charts, data, 'stored')}
            stacked={stacked}
          />
        </sim.stored.Frame>
      ) : race?.timing === false && layout.tab.id === RACE_TAB.id ? (
        // Once, and not in every pane.
        <p className="race__state">{NOT_SAVED}</p>
      ) : race !== null ? (
        <StoredRaceContext value={race}>
          <LayoutView
            layout={layout}
            charts={chartsFor(STORED_CHARTS, race, 'stored')}
            stacked={stacked}
          />
        </StoredRaceContext>
      ) : (
        <div className="race__state" role="status">
          {cars === 'failed' ? (
            <>
              <p>The timing could not be loaded.</p>
              <button type="button" className="button" onClick={reload}>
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

/** The page of the guide about each tab. */
function guideOf(tab: string, ofSim: boolean): string {
  switch (tab) {
    case LAPS_TAB.id:
      return 'compare';
    case CORNERS_TAB.id:
    case HISTOGRAMS:
    case SCATTER:
      return tab;
    default:
      return ofSim ? 'stored-car' : 'stored';
  }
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
  data,
  search,
  own,
  onlyCorners,
  children,
}: {
  data: StoredSessionData;
  search: CompareSearch;
  own: OwnLaps;
  onlyCorners: boolean;
  children: (compared: ComparedLaps) => ReactNode;
}) {
  return children(useComparedLaps(data, own, search, onlyCorners));
}

/** What the charts share, whoever is chosen. */
function describe(
  cars: readonly CarTiming[],
  isRace: boolean,
): Omit<StoredRace, 'driver' | 'select' | 'timing'> {
  const reports = raceReport(withOwnNames(cars), isRace);
  const field = cars.map(({ entryNumber, displayName, simCarClassId = null }) => ({
    driverKey: String(entryNumber),
    displayName,
    simCarClassId,
  }));

  return { isRace, cars: reports, names: shortNames(field), classes: carClasses(field) };
}
