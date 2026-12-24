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
  const { subscribe, getRecent } = runningLap;
  const now = useSyncExternalStore(subscribe, getRecent, getRecent);
  if (now === null) {
    return <p className="race__state">No telemetry yet</p>;
  }

  const compared = Object.values(now.reference).some((values) =>
    values.some((value) => !Number.isNaN(value)),
  );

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
                  now={now.values[row.key]?.at(-1)}
                  reference={compared ? now.reference[row.key]?.at(-1) : null}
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
      const values = now?.values[row.key];
      if (now == null || values === undefined) {
        return;
      }

      const reference = now.reference[row.key]!;
      const lap = get();
      const range = rowRange(row, [
        values,
        reference,
        // With all of the lap, so that the scale does not move with the car.
        lap?.lap.values[row.key] ?? [],
        lap?.reference?.values[row.key] ?? [],
      ]);
      const aid = (series: typeof now.values) =>
        row.aid === undefined ? undefined : series[row.aid];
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
        aid: aid(now.values),
        referenceAid: aid(now.reference),
      });
    },
    [row, recent, get],
  );

  return <canvas ref={useMovingCanvas(draw, version)} aria-hidden="true" />;
}
