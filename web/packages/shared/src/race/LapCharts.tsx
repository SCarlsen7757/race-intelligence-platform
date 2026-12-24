import { useCallback, useEffect, useMemo } from 'react';
import { ticks } from '../compare/scale';
import { colours, useCanvas } from '../compare/useCanvas';
import { formatLapTime } from '../format/format';
import type { LapHistoryMessage } from '../live/contracts';
import { useLive, useStoreSlice } from '../live/useLive';
import { drawLapLines, type LapLines } from './drawLapLines';
import { formatPlace } from './formatPlace';
import type { RaceStory } from './RaceBook';
import { useRaceSession } from './session';

/** This many cars on each side of the driver. */
const EACH_SIDE = 2;
/** Slower laps than this, against the best, are left out. They have a stop or a mistake in them. */
const SLOWEST = 1.06;
const LEAST_MS = 1000;
const FINISHED = 1;

function LapCanvas({ name, drawing }: { name: string; drawing: LapLines }) {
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
  const at = standings.findIndex((standing) => standing === driver);
  const shown = [
    selected,
    ...standings
      .slice(Math.max(0, at - EACH_SIDE), at + EACH_SIDE + 1)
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

/** What to draw of these drivers, the chosen one first. Null when nobody has a lap time. */
export function lapTimes(
  drivers: readonly string[],
  histories: Readonly<Record<string, LapHistoryMessage>>,
  names: ReadonlyMap<string, string>,
): LapLines | null {
  const timed = drivers.map((key) =>
    (histories[key]?.laps ?? []).flatMap(({ lapNumber: lap, lapTimeMs: value }) =>
      value == null || value <= 0 ? [] : [{ lap, value }],
    ),
  );
  const best = Math.min(...timed.flat().map(({ value }) => value));
  const lines = drivers.map((key, i) => ({
    name: names.get(key) ?? '',
    chosen: i === 0,
    out: false,
    points: timed[i]!.filter(({ value }) => value <= best * SLOWEST),
    stops: [],
  }));
  const shown = lines.flatMap(({ points }) => points);
  if (shown.length === 0) {
    return null;
  }

  const slowest = Math.max(best + LEAST_MS, ...shown.map(({ value }) => value));
  const all = timed.flat().map(({ lap }) => lap);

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
    () => positions(story, selected, names, out.split('\n')),
    [story, selected, names, out],
  );

  return drawing === null ? (
    <p className="race__state">No laps yet</p>
  ) : (
    <LapCanvas name="Positions" drawing={drawing} />
  );
}

export function positions(
  { laps }: RaceStory,
  selected: string,
  names: ReadonlyMap<string, string>,
  out: readonly string[],
): LapLines | null {
  const lines = [...laps].map(([key, booked]) => ({
    name: names.get(key) ?? '',
    chosen: key === selected,
    out: out.includes(key),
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
