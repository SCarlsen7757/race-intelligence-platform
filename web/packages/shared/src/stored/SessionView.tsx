import { useCallback, useEffect, useId, useMemo, type ReactNode } from 'react';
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
  type NeededLaps,
  type OwnLaps,
} from '../compare/useComparedLaps';
import type { CarTiming } from '../history/contracts';
import { driversOf, withOwnNames } from '../history/drivers';
import { chartsFor, type ShownCharts, type Without } from '../layout/catalogue';
import { EditButtons } from '../layout/EditButtons';
import { LayoutView } from '../layout/LayoutView';
import { chartsOf } from '../layout/pane';
import type { ReadyTab } from '../layout/TabStore';
import { TabRow } from '../layout/TabRow';
import { leastOf, useLayout, useStacked, type Layout, type TabSearch } from '../layout/useLayout';
import { DriverPicker } from '../race/DriverPicker';
import { carClasses } from '../race/classes';
import { ClassList } from '../race/ClassMark';
import { shortNames } from '../race/names';
import { ReplayButton } from '../replay/ReplayButton';
import { CarName } from '../sessions/CarName';
import { trackLabel } from '../sessions/trackLabel';
import { sessionTypeName, useSim, type SimBase, type SimDefinition } from '../sim/sim';
import { Page } from '../ui/Page';
import { TryAgain } from '../ui/TryAgain';
import { LAPS_TAB, PACE_TAB, RACE_TAB, STORED_CHARTS } from './charts';
import { hasTelemetry, ownTiming, raceReport, withTelemetry } from './raceReport';
import { rememberDriver } from './lastDriver';
import { StoredRaceContext, type StoredRace } from './session';
import { useStoredTiming } from './useStoredTiming';

/** What the address says is on screen. */
export interface SessionSearch extends CompareSearch, TabSearch {
  /** The number of the driver in the timing. */
  readonly driver?: number;
  /** Of the charts that the app adds, see {@link SimDefinition.stored}. */
  readonly settings?: string;
}

export type SessionChange = CompareChange & {
  readonly driver?: number | undefined;
  readonly tab?: string;
  readonly settings?: string | undefined;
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

/** The other page that compares laps, see {@link LAPS_TAB}. */
const CORNERS_TAB: ReadyTab = {
  id: 'corners',
  name: 'Corners',
  pane: { chart: 'corners' },
  fixed: true,
};
const HISTOGRAMS = 'histograms';
const SCATTER = 'scatter';

const ONLY_IN_A_RACE = [RACE_TAB.id];

const FOR_LAPS: NeededLaps = { compared: true, timings: true };
const FOR_CORNERS: NeededLaps = { compared: false, timings: true };
const FOR_SAMPLED: NeededLaps = { compared: false, timings: false };

/** The tabs that come with the dashboard. */
function readyTabs({ laps, stored }: SimDefinition): readonly ReadyTab[] {
  const { distributions, relations } = laps;

  return [
    LAPS_TAB,
    CORNERS_TAB,
    ...(distributions.charts.length === 0
      ? []
      : [{ id: HISTOGRAMS, name: 'Histograms', pane: distributions.pane, fixed: true as const }]),
    ...(relations.charts.length === 0
      ? []
      : [{ id: SCATTER, name: 'Scatter', pane: relations.pane, fixed: true as const }]),
    RACE_TAB,
    PACE_TAB,
    ...stored.tabs,
  ];
}

/** One stored session: the laps of a driver against each other, and how it went for everybody. */
export function SessionView({ data, search, onSearch, onMoved }: SessionViewProps) {
  const sim = useSim();
  const { session, entryNumber, driver, laps, sampledLapNumbers } = data;
  const isRace = session.sessionType === sim.raceSessionType;
  const layout = useLayout('stored', readyTabs(sim), isRace ? undefined : ONLY_IN_A_RACE);
  const charts = useMemo(() => [...STORED_CHARTS, ...sim.stored.charts], [sim]);
  const least = useMemo(
    () => leastOf(new Map([...charts, ...sampledCharts(sim)].map((chart) => [chart.id, chart]))),
    [sim, charts],
  );
  const stacked = useStacked(layout, least);
  const shown = chartsOf(layout.tab.pane).map(({ chart }) => chart);
  const isOfSim = (chart: string) => sim.stored.charts.some(({ id }) => id === chart);
  const ofSim = !layout.tab.fixed && shown.some(isOfSim);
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
  const timing = useMemo(() => ({ cars, reload }), [cars, reload]);

  const lap = chosenLap(sampledLapNumbers, laps, search.lap);
  const onLap = useCallback(
    (number: number) => {
      if (sampledLapNumbers.includes(number)) {
        onSearch({ lap: number });
      }
    },
    [sampledLapNumbers, onSearch],
  );

  const onSettings = useCallback(
    (settings: string | undefined) => onSearch({ settings }),
    [onSearch],
  );

  // Those who sent data are not always in the timing, and can have the same name as somebody who is.
  const people = useMemo(() => {
    const inTiming = Array.isArray(cars) ? withTelemetry(cars, session) : [];
    const others = driversOf(session).filter((one) =>
      inTiming.every((car) => car.entryNumber !== one.entryNumber),
    );
    const own = withOwnNames([
      ...inTiming.map(({ entryNumber, displayName }) => ({ entryNumber, displayName })),
      ...others.map(({ entryNumber, name }) => ({ entryNumber, displayName: name })),
    ]);
    return {
      inTiming,
      others,
      ownNames: new Map(own.map(({ entryNumber, displayName }) => [entryNumber, displayName])),
    };
  }, [cars, session]);
  const everybody = useMemo(
    () =>
      people.inTiming.length === 0
        ? null
        : describe(people.inTiming, people.ownNames, isRace, sim.carClassGroup),
    [people, isRace, sim],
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
        people.ownNames,
        isRace,
        sim.carClassGroup,
      ),
    [entryNumber, driver, laps, people, isRace, sim],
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
    () => [
      ...(everybody?.cars ?? []).map((car) => ({
        driverKey: car.key,
        displayName: car.displayName,
        tier: hasTelemetry(car) ? ('Self' as const) : ('Observed' as const),
      })),
      ...people.others.map(({ entryNumber, hasTelemetry: sampled }) => ({
        driverKey: String(entryNumber),
        displayName: people.ownNames.get(entryNumber)!,
        tier: sampled ? ('Self' as const) : ('Observed' as const),
      })),
    ],
    [everybody, people],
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
  // Never somebody else in place of one who is not in the timing.
  const shownDriver = known?.cars.find(({ key }) => key === selected) ?? alone.cars[0]!;
  const names = useMemo(() => new Map([...alone.names, ...(known?.names ?? [])]), [alone, known]);
  const race: StoredRace | null = known && {
    ...known,
    names,
    timing: everybody !== null,
    driver: shownDriver,
    select,
  };
  const withoutTiming: Without | null =
    race !== null
      ? null
      : cars === 'failed'
        ? { reason: 'The timing could not be loaded.', retry: reload }
        : { reason: 'Loading…' };
  const canReplay = session.recordings.some((recording) => recording.hasTelemetry);

  return (
    <Page
      title={trackLabel(session.trackName, session.layoutName)}
      tab={[
        trackLabel(session.trackName, session.layoutName),
        sessionTypeName(sim, session.sessionType),
        name,
      ]
        .filter((part) => part !== undefined)
        .join(', ')}
      layoutId={session.layoutId}
      details={
        <>
          {sessionTypeName(sim, session.sessionType)}
          {driver?.carName !== undefined && (
            <>
              {', '}
              <CarName name={driver.carName} details={driver.details} />
            </>
          )}
          {name !== undefined && `, ${name}`}
          {driver?.driverMismatch === true && ', account not linked to the uploader'}
        </>
      }
      car={{
        src:
          shownDriver.simLiveryId === undefined
            ? sim.pictures.recorded(driver?.details).livery
            : sim.pictures.livery(shownDriver.simLiveryId),
        alt: driver?.carName === undefined ? `The car of ${shownDriver.displayName}` : '',
      }}
      guide={guideOf(layout.tab.id, ofSim && shown.every(isOfSim))}
      links={
        <>
          {canReplay && <ReplayButton sessionId={session.sessionId} driver={entryNumber} />}
          {!stacked && <EditButtons layout={layout} charts={charts} />}
        </>
      }
      fill={(!comparing || sampled) && !stacked}
      row={
        <TabRow layout={layout} canEdit={!stacked}>
          {known !== null && <ClassList classes={known.classes} />}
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
      {comparing && lap === null ? (
        <p className="compare__state">{NO_TELEMETRY.reason}</p>
      ) : comparing ? (
        <Compared
          key={selected}
          data={data}
          search={search}
          own={own}
          needed={corners ? FOR_CORNERS : sampled ? FOR_SAMPLED : FOR_LAPS}
        >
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
                shown={shown}
                timing={timing}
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
      ) : (
        <sim.stored.Frame
          data={data}
          lap={lap}
          onLap={onLap}
          settings={search.settings}
          onSettings={onSettings}
          needed={ofSim}
        >
          {(withoutCar) => (
            <StoredRaceContext value={race}>
              <Charts
                layout={layout}
                charts={
                  new Map([
                    ...chartsFor(STORED_CHARTS, race, 'stored', withoutTiming),
                    ...chartsFor(
                      sim.stored.charts,
                      data,
                      'stored',
                      lap === null ? NO_TELEMETRY : withoutCar,
                    ),
                  ])
                }
                stacked={stacked}
              />
            </StoredRaceContext>
          )}
        </sim.stored.Frame>
      )}
    </Page>
  );
}

const NO_TELEMETRY: Without = { reason: 'No telemetry stored' };

/** The charts of a tab. When all of them are without data for the same reason, it is said once. */
function Charts({
  layout,
  charts,
  stacked,
}: {
  layout: Layout;
  charts: ShownCharts;
  stacked: boolean;
}) {
  const [first, ...others] = chartsOf(layout.tab.pane).map(({ chart }) => charts.get(chart));
  const missing = first?.missing ?? null;
  if (layout.editing || missing === null || others.some((chart) => chart?.missing !== missing)) {
    return <LayoutView layout={layout} charts={charts} stacked={stacked} />;
  }

  const failed = first?.retry !== undefined;
  return (
    <div className="race__state">
      <p role="status">{failed && missing}</p>
      {failed ? <TryAgain retry={first.retry} /> : <p>{missing}</p>}
    </div>
  );
}

/** The page of the guide about each tab. */
function guideOf(tab: string, isCar: boolean): string {
  switch (tab) {
    case LAPS_TAB.id:
      return 'compare';
    case CORNERS_TAB.id:
    case HISTOGRAMS:
    case SCATTER:
      return tab;
    default:
      return isCar ? 'stored-car' : 'stored';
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
  const id = useId();

  return (
    <div className="driver-picker">
      <label htmlFor={id}>Lap</label>
      <select id={id} value={lap} onChange={(event) => onLap(Number(event.target.value))}>
        {laps.map((number) => (
          <option key={number} value={number}>
            {number}
          </option>
        ))}
      </select>
    </div>
  );
}

/** The laps that are compared. They are only loaded while a tab is about them. */
function Compared({
  data,
  search,
  own,
  needed,
  children,
}: {
  data: StoredSessionData;
  search: CompareSearch;
  own: OwnLaps;
  needed: NeededLaps;
  children: (compared: ComparedLaps) => ReactNode;
}) {
  return children(useComparedLaps(data, own, search, needed));
}

/** What the charts share, whoever is chosen. */
function describe(
  cars: readonly CarTiming[],
  ownNames: ReadonlyMap<number, string>,
  isRace: boolean,
  groupOf: SimBase['carClassGroup'],
): Omit<StoredRace, 'driver' | 'select' | 'timing'> {
  const reports = raceReport(
    cars
      .toSorted((a, b) => a.entryNumber - b.entryNumber)
      .map((car) => ({
        ...car,
        displayName: ownNames.get(car.entryNumber) ?? car.displayName,
      })),
    isRace,
  );
  const field = cars.map(({ entryNumber, displayName, simCarClassId = null }) => ({
    driverKey: String(entryNumber),
    displayName,
    simCarClassId,
  }));

  return { isRace, cars: reports, names: shortNames(field), classes: carClasses(field, groupOf) };
}
