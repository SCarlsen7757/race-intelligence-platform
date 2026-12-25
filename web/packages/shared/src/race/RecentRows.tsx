import { useCallback, useSyncExternalStore } from 'react';
import { drawTrace } from '../compare/drawTrace';
import type { TraceRow } from '../compare/simLaps';
import { ChannelNumbers, RowFrame, rowRange } from '../compare/TraceRows';
import { colours, useMovingCanvas } from '../compare/useCanvas';
import type { ChartProps } from '../layout/catalogue';
import { useSim } from '../sim/sim';
import { RECENT_SECONDS } from './recent';
import type { RunningLap } from './runningLap';
import { useRaceSession } from './session';

const VIEW = [-RECENT_SECONDS, 0] as const;
const EVERY_SECOND = Array.from({ length: RECENT_SECONDS - 1 }, (_, i) => -i - 1);

/** The last seconds of driving, with now at the right edge and the lap before under it. */
export function RecentRows({ show }: ChartProps) {
  const { rows } = useSim().laps;
  const { runningLap } = useRaceSession();
  return (
    runningLap !== null && (
      <Rows
        rows={show.flatMap((id) => rows.filter(({ key }) => key === id))}
        runningLap={runningLap}
      />
    )
  );
}

function Rows({ rows, runningLap }: { rows: readonly TraceRow[]; runningLap: RunningLap }) {
  const { subscribe, getRecent } = runningLap;
  const now = useSyncExternalStore(subscribe, getRecent, getRecent);
  if (now === null) {
    return <p className="race__state">No telemetry yet</p>;
  }

  const { compared } = now;

  return (
    <div className="live-lap">
      <h2>
        <span className="lap-picker__line" />
        Last {RECENT_SECONDS} s
        {compared && (
          <>
            <span className="lap-picker__line lap-picker__line--reference" />
            Lap before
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
                <ChannelNumbers
                  now={now.of(row.key)?.values.at(-1)}
                  reference={compared ? now.of(row.key)?.reference.at(-1) : null}
                  decimals={row.decimals}
                />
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
      const series = now?.of(row.key);
      if (now == null || series === undefined) {
        return;
      }

      const { values, reference } = series;
      const aid = row.aid === undefined ? undefined : now.of(row.aid);
      const lap = get();
      const range = rowRange(row, [
        values,
        reference,
        // With all of the lap, so that the scale does not move with the car.
        lap?.lap.values[row.key] ?? [],
        lap?.reference?.values[row.key] ?? [],
      ]);
      drawTrace(g, width, height, colours(g.canvas), {
        values,
        reference,
        range,
        places: now.time,
        view: VIEW,
        marks: EVERY_SECOND,
        colour: row.colour,
        step: row.step ?? false,
        fill: row.fill ?? false,
        aid: aid?.values,
        referenceAid: aid?.reference,
      });
    },
    [row, recent, get],
  );

  return <canvas ref={useMovingCanvas(draw, version)} aria-hidden="true" />;
}
