import { useCallback, useMemo } from 'react';
import { canvasFont, colours, useCanvas } from '../compare/useCanvas';
import { ticks } from '../compare/scale';
import type { PlaceLog } from './CarTracker';
import { gapHistory, gapInWords, type GapPoint } from './gaps';
import { useRaceSession } from './session';

/** This many cars on each side of the driver. */
const EACH_SIDE = 2;
const LAPS = 10;
const EVERY_SECONDS = 3;
/** The scale has room for this much, however close the cars are. */
const LEAST_SECONDS = 3;
/** And for no more than this much more than the gaps are now, so that one far off does not flatten the rest. */
const ROOM = 1.5;
const LABEL_WIDTH = 46;
const LABEL_HEIGHT = 15;
const PADDING = 9;

interface Line {
  readonly key: string;
  readonly name: string;
  readonly points: readonly GapPoint[];
}

/** Every line again, once a second. The logs grow, so the second is what says that they have changed. */
function useLines(
  logs: ReadonlyMap<string, PlaceLog>,
  driverKey: string,
  rivals: string,
  names: ReadonlyMap<string, string>,
  second: number,
): readonly Line[] {
  return useMemo(() => {
    const driver = logs.get(driverKey);
    const now = driver?.progress.at(-1);
    if (driver === undefined || now === undefined || second === 0) {
      return [];
    }

    return rivals
      .split('\n')
      .filter(Boolean)
      .flatMap((key) => {
        const log = logs.get(key);
        return log === undefined
          ? []
          : [
              {
                key,
                name: names.get(key) ?? '',
                points: gapHistory(driver, log, now - LAPS, EVERY_SECONDS),
              },
            ];
      });
  }, [logs, driverKey, rivals, names, second]);
}

/** The gaps to the cars around the driver over the last laps. Ahead is up. */
export function GapChart() {
  const { race, standings, driver, selected, names } = useRaceSession();
  const at = standings.findIndex((standing) => standing === driver);
  const rivals = standings
    .slice(Math.max(0, at - EACH_SIDE), at + EACH_SIDE + 1)
    .filter((other) => other !== driver && other.car !== null)
    .map((other) => other.row.driverKey)
    .join('\n');
  const lines = useLines(race.logs, selected, rivals, names, Math.floor(race.at));
  const canvas = useCanvas(
    useCallback(
      (g: CanvasRenderingContext2D, width: number, height: number) =>
        draw(g, width, height, colours(g.canvas), lines),
      [lines],
    ),
  );

  return (
    <div className="gaps">
      <h2>Gaps</h2>
      <canvas ref={canvas} aria-hidden="true" />
      <p className="visually-hidden">
        {lines
          .flatMap((line) => {
            const seconds = last(line)?.seconds;
            return seconds === undefined ? [] : [`${line.name}: ${gapInWords(seconds)}`];
          })
          .join(', ')}
      </p>
    </div>
  );
}

const last = (line: Line) => line.points.findLast(({ seconds }) => !Number.isNaN(seconds));

function draw(
  g: CanvasRenderingContext2D,
  width: number,
  height: number,
  colour: (name: string) => string,
  lines: readonly Line[],
): void {
  const shown = lines.filter((line) => last(line) !== undefined);
  const known = shown.flatMap((line) =>
    line.points.filter(({ seconds }) => !Number.isNaN(seconds)),
  );
  if (known.length === 0) {
    return;
  }

  const room = Math.max(
    LEAST_SECONDS,
    ROOM * Math.max(...shown.map((line) => Math.abs(last(line)!.seconds))),
  );
  const low = Math.max(-room, Math.min(-1, ...known.map(({ seconds }) => seconds)));
  const high = Math.min(room, Math.max(1, ...known.map(({ seconds }) => seconds)));
  const from = Math.min(...known.map(({ lap }) => lap));
  const to = Math.max(from + 1, ...known.map(({ lap }) => lap));
  const right = width - LABEL_WIDTH;
  const bottom = height - 18;
  const x = (lap: number) => ((lap - from) / (to - from)) * right;
  const y = (seconds: number) =>
    PADDING + ((seconds - low) / (high - low)) * (bottom - 2 * PADDING);

  g.font = canvasFont(g.canvas);
  g.textBaseline = 'middle';
  g.lineJoin = 'round';

  g.save();
  g.beginPath();
  g.rect(0, 0, right, bottom);
  g.clip();
  const levels = ticks(low, high, (high - low) / Math.max(2, bottom / 34));
  for (const level of levels) {
    g.strokeStyle = colour(level === 0 ? '--ink' : '--grid');
    g.beginPath();
    g.moveTo(0, Math.round(y(level)) + 0.5);
    g.lineTo(right, Math.round(y(level)) + 0.5);
    g.stroke();
  }

  g.lineWidth = 1.8;
  g.strokeStyle = colour('--reference');
  for (const line of shown) {
    g.beginPath();
    let open = false;
    for (const { lap, seconds } of line.points) {
      if (Number.isNaN(seconds)) {
        open = false;
      } else if (open) {
        g.lineTo(x(lap), y(seconds));
      } else {
        g.moveTo(x(lap), y(seconds));
        open = true;
      }
    }
    g.stroke();
  }
  g.restore();

  const text = (words: string, left: number, top: number) => {
    g.strokeStyle = colour('--ground');
    g.lineWidth = 3;
    g.strokeText(words, left, top);
    g.fillText(words, left, top);
  };

  g.fillStyle = colour('--muted');
  for (const level of levels) {
    text(`${Math.abs(level)}${level === 0 ? '' : ' s'}`, 3, y(level));
  }

  for (const lap of ticks(from, to, Math.max(1, (to - from) / 10))) {
    // The first whole lap done is the start of the second.
    const at = x(lap);
    if (at > 24 && at < right - 10) {
      text(`${lap + 1}`, at, height - 7);
    }
  }
  text('Lap', 3, height - 7);

  g.fillStyle = colour('--ink');
  const ends = shown
    .map((line) => ({ name: line.name, at: y(Math.min(high, Math.max(low, last(line)!.seconds))) }))
    .sort((a, b) => a.at - b.at);
  ends.forEach((end, i) => {
    if (i > 0) {
      end.at = Math.max(end.at, ends[i - 1]!.at + LABEL_HEIGHT);
    }
  });
  const over = (ends.at(-1)?.at ?? 0) - (bottom - PADDING / 2);
  for (const { name, at } of ends) {
    g.fillText(name, right + 8, at - Math.max(0, over));
  }
}
