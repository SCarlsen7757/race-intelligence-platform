import { useCallback, useEffect, useMemo } from 'react';
import { ticks } from '../compare/scale';
import { colours, useCanvas } from '../compare/useCanvas';
import { formatLapTime } from '../format/format';
import type { LapRecord } from '../live/contracts';
import { useLive, useStoreSlice } from '../live/useLive';
import { drawLapLines, type LapLine, type LapLines } from './drawLapLines';
import { formatPlace } from './formatPlace';
import type { BookedLap } from './RaceBook';
import { useRaceSession } from './session';

/** This many cars on each side of the driver. */
export const EACH_SIDE = 2;
/** Laps this many times slower than the best are left out. They have a stop or a mistake in them. */
const SLOWEST = 1.06;
const LEAST_MS = 1000;
const FINISHED = 1;

/** A chart with a line for each car, lap by lap. */
export function LapCanvas({ name, drawing }: { name: string; drawing: LapLines }) {
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        drawLapLines(g, width, height, colours(g.canvas), drawing),
      [drawing],
    ),
  );

  return (
    <div className="gaps">
      <h2>{name}</h2>
      <canvas ref={canvas} aria-hidden="true" />
    </div>
  );
}

/** The laps of the driver and the cars around, over each other. */
export function LapTimes() {
  const { store, connection } = useLive();
  const { standings, driver, selected, names } = useRaceSession();
  // Those that the driver races against, as far as the simulator tells.
  const rivals = standings.filter(({ row }) => row.simCarClassId === driver?.row.simCarClassId);
  const at = rivals.findIndex((standing) => standing === driver);
  const shown = [
    selected,
    ...(at < 0 ? [] : rivals.slice(Math.max(0, at - EACH_SIDE), at + EACH_SIDE + 1))
      .map(({ row }) => row.driverKey)
      .filter((key) => key !== selected),
  ].join('\n');
  const histories = useStoreSlice(store, store.getLapHistories);

  useEffect(() => {
    const keys = shown.split('\n');
    keys.forEach((key) => connection.subscribeLapHistory(key));
    return () => keys.forEach((key) => connection.unsubscribeLapHistory(key));
  }, [connection, shown]);

  const drawing = useMemo(
    () => lapTimes(shown.split('\n'), histories, names),
    [shown, histories, names],
  );

  return drawing === null ? (
    <p className="race__state">No laps yet</p>
  ) : (
    <LapCanvas name="Lap times" drawing={drawing} />
  );
}

/** The laps near a driver's own best one, which has to be a lap that counted. */
function ordinary(laps: readonly LapRecord[]): LapLine['points'] {
  const timed = laps.flatMap(({ lapNumber: lap, lapTimeMs: value, valid }) =>
    value == null || value <= 0 ? [] : [{ lap, value, valid: valid !== false }],
  );
  const counted = timed.filter(({ valid }) => valid);
  const best = Math.min(...(counted.length > 0 ? counted : timed).map(({ value }) => value));

  return timed.filter(({ value }) => value <= best * SLOWEST && value >= best / SLOWEST);
}

/** What to draw of these drivers, the chosen one first. Null when nobody has a lap time. */
export function lapTimes(
  drivers: readonly string[],
  histories: Readonly<Record<string, { readonly laps: readonly LapRecord[] }>>,
  names: ReadonlyMap<string, string>,
): LapLines | null {
  const lines = drivers.map((key, i) => ({
    name: names.get(key) ?? '',
    chosen: i === 0,
    out: false,
    points: ordinary(histories[key]?.laps ?? []),
    stops: [],
  }));
  const shown = lines.flatMap(({ points }) => points);
  if (shown.length === 0) {
    return null;
  }

  const best = Math.min(...shown.map(({ value }) => value));
  const slowest = Math.max(best + LEAST_MS, ...shown.map(({ value }) => value));
  const all = drivers.flatMap((key) => histories[key]?.laps ?? []).map((lap) => lap.lapNumber);

  return {
    lines,
    laps: [Math.min(...all), Math.max(...all)],
    range: [slowest, best],
    levels: ticks(best, slowest, (slowest - best) / 4),
    label: (value) => formatLapTime(value).slice(0, -2),
  };
}

/** The place of every car at the end of every lap. */
export function Positions() {
  const { race, selected, names, standings } = useRaceSession();
  const { story } = race;
  const out = standings
    .filter(({ row }) => row.finishStatus > FINISHED)
    .map(({ row }) => row.driverKey)
    .join('\n');
  const drawing = useMemo(
    () => positions(story.laps, selected, names, out.split('\n')),
    [story, selected, names, out],
  );

  return drawing === null ? (
    <p className="race__state">No laps yet</p>
  ) : (
    <LapCanvas name="Positions" drawing={drawing} />
  );
}

export function positions(
  laps: ReadonlyMap<string, readonly Omit<BookedLap, 'at'>[]>,
  selected: string,
  names: ReadonlyMap<string, string>,
  out: readonly string[],
): LapLines | null {
  const lines = [...laps].map(([key, booked]) => ({
    name: names.get(key) ?? '',
    chosen: key === selected,
    out: out.includes(key) || !names.has(key),
    points: booked.flatMap(({ lap, position }) =>
      position === null ? [] : [{ lap, value: position }],
    ),
    stops: booked.filter(({ pit }) => pit).map(({ lap }) => lap),
  }));
  const points = lines.flatMap((line) => line.points);
  const last = Math.max(...points.map(({ lap }) => lap));
  if (points.length === 0 || last === 0) {
    return null;
  }

  const places = Math.max(2, ...points.map(({ value }) => value));
  return {
    lines,
    laps: [Math.min(...points.map(({ lap }) => lap)), last],
    range: [1, places],
    levels: [1, ...ticks(2, places, Math.max(1, places / 6))],
    label: formatPlace,
    crowd: true,
  };
}
