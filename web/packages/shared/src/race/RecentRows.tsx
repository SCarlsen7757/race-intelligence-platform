import { useCallback, useSyncExternalStore } from 'react';
import { drawTrace } from '../compare/drawTrace';
import type { TraceRow } from '../compare/simLaps';
import { ChannelNumbers, RowFrame, rowRange } from '../compare/TraceRows';
import { colours, useMovingCanvas } from '../compare/useCanvas';
import { RECENT_SECONDS } from './recent';
import type { RunningLap } from './runningLap';
import { useRaceSession } from './session';

const VIEW = [-RECENT_SECONDS, 0] as const;
const EVERY_SECOND = Array.from({ length: RECENT_SECONDS - 1 }, (_, i) => -i - 1);

/** The last seconds of driving, with now at the right edge and the lap before under it. */
export function RecentRows({ rows }: { rows: readonly TraceRow[] }) {
  const { runningLap } = useRaceSession();
  return runningLap !== null && <Rows rows={rows} runningLap={runningLap} />;
}

function Rows({ rows, runningLap }: { rows: readonly TraceRow[]; runningLap: RunningLap }) {
  const { subscribe, get } = runningLap;
  const shown = useSyncExternalStore(subscribe, get, get);
  if (shown === null) {
    return <p className="race__state">No lap yet</p>;
  }

  const { lap, at, previous } = shown;

  return (
    <div className="live-lap">
      <h2>
        <span className="lap-picker__line" />
        Last {RECENT_SECONDS} s
        {previous !== null && (
          <>
            <span className="lap-picker__line lap-picker__line--reference" />
            Lap {previous.number}
          </>
        )}
      </h2>
      <div className="traces">
        <div className="traces__rows">
          {rows.map((row) => (
            <RowFrame
              key={row.key}
              name={row.name}
              unit={row.unit}
              height={row.raceHeight ?? row.height}
              value={
                <ChannelNumbers row={row} lap={lap} reference={previous?.lap ?? null} at={at} />
              }
            >
              <RecentCanvas row={row} runningLap={runningLap} />
            </RowFrame>
          ))}
        </div>
      </div>
    </div>
  );
}

function RecentCanvas({ row, runningLap }: { row: TraceRow; runningLap: RunningLap }) {
  const { recent, version, get } = runningLap;
  const draw = useCallback(
    (g: CanvasRenderingContext2D, width: number, height: number) => {
      const now = recent();
      const values = now?.values[row.key];
      if (now == null || values === undefined) {
        return;
      }

      const reference = now.reference[row.key]!;
      const aid = (series: typeof now.values) =>
        row.aid === undefined ? undefined : series[row.aid];
      drawTrace(g, width, height, colours(g.canvas), {
        values,
        reference,
        // With the whole lap before, so that the scale does not move with the car.
        range: rowRange(row, [values, reference, get()?.previous?.lap.values[row.key] ?? []]),
        places: now.time,
        view: VIEW,
        marks: EVERY_SECOND,
        colour: row.colour,
        step: row.step ?? false,
        fill: row.fill ?? false,
        aid: aid(now.values),
        referenceAid: aid(now.reference),
      });
    },
    [row, recent, get],
  );

  return <canvas ref={useMovingCanvas(draw, version)} aria-hidden="true" />;
}
