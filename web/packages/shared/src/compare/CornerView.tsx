import { isShortcut } from '../ui/buttons';
import { TryAgain } from '../ui/TryAgain';
import { useMemo, useRef, useState, type CSSProperties, type KeyboardEvent } from 'react';
import { formatLapTime, formatSigned } from '../format/format';
import { writePart, type CompareChange } from './comparison';
import { cornerTimes, type CornerRow, type CornerTimes } from './cornerTimes';
import { formatPlace, type Track } from './track';
import type { ComparedLaps } from './useComparedLaps';
import { cornerLap, useSettledCorners } from './useSettledCorners';

/** What is lost in one corner to be shown as strongly as it can be. */
const FULL_COLOUR_SECONDS = 0.3;

const rowName = ({ corner }: CornerRow): string =>
  corner === null ? 'Lap' : corner === 0 ? 'Line' : String(corner);

/** Every lap in every corner, against the best that was driven there. */
export function CornerView({
  compared,
  onOpen,
}: {
  compared: ComparedLaps;
  /** Shows a lap at one corner, against the one that was best there. */
  onOpen: (change: CompareChange) => void;
}) {
  const { track, entries, own } = compared;
  const { timings, refused } = own;
  const corners = useSettledCorners(compared);
  const isNoneValid = cornerLap(compared) === null;
  // The best is not known before every lap is there, and numbers that change cannot be read.
  const settled =
    corners !== null &&
    entries.every(
      ({ number, recorded }) => !recorded || timings.has(number) || refused.has(number),
    );
  const times = useMemo(
    () => (settled && !isNoneValid ? cornerTimes(corners, track, entries, timings) : null),
    [settled, isNoneValid, corners, track, entries, timings],
  );

  if (times !== null) {
    return <CornerTable track={track} times={times} onOpen={onOpen} />;
  }

  return (
    <div className="compare__state">
      {!settled && !own.failed && <p>Loading laps…</p>}
      <p role="status">
        {settled ? 'No valid lap to compare with' : own.failed && 'The laps could not be loaded.'}
      </p>
      {!settled && own.failed && <TryAgain retry={own.retry} />}
    </div>
  );
}

function CornerTable({
  track,
  times: { laps, rows },
  onOpen,
}: {
  track: Track;
  times: CornerTimes;
  onOpen: (change: CompareChange) => void;
}) {
  const table = useRef<HTMLTableElement>(null);
  /** The one cell that Tab stops at. The arrow keys move between them. */
  const [stop, setStop] = useState<string | null>(null);
  const cells = rows.flatMap(({ losses }, row) =>
    losses.flatMap((loss, lap) => (Number.isNaN(loss) ? [] : [`${row}-${lap}`])),
  );
  const reached = stop !== null && cells.includes(stop) ? stop : cells[0];

  /** Left and right go on in the next row, so that every number can be reached. */
  const nextTo = (from: string, key: string): string | undefined => {
    const [row, lap] = from.split('-');
    switch (key) {
      case 'ArrowLeft':
        return cells[cells.indexOf(from) - 1];
      case 'ArrowRight':
        return cells[cells.indexOf(from) + 1];
      case 'ArrowUp':
      case 'ArrowDown': {
        const along = cells.filter((cell) => cell.split('-')[1] === lap);
        return along[along.indexOf(from) + (key === 'ArrowUp' ? -1 : 1)];
      }
      case 'Home':
        return cells.find((cell) => cell.split('-')[0] === row);
      case 'End':
        return cells.findLast((cell) => cell.split('-')[0] === row);
      default:
        return undefined;
    }
  };
  const move = (event: KeyboardEvent) => {
    const from = (event.target as HTMLElement).dataset.cell;
    const next = from === undefined || isShortcut(event) ? undefined : nextTo(from, event.key);
    if (next !== undefined) {
      event.preventDefault();
      table.current!.querySelector<HTMLElement>(`[data-cell="${next}"]`)!.focus();
    }
  };

  const open = ({ part, best, second }: CornerRow, lap: number) =>
    onOpen({
      lap,
      ref: (best!.lap === lap ? second : best!.lap) ?? undefined,
      refSession: undefined,
      part: writePart(track, part),
    });

  return (
    <div className="corners">
      <table ref={table} role="grid" onKeyDown={move}>
        <caption className="visually-hidden">Corners</caption>
        <thead>
          <tr>
            <th scope="col">Corner</th>
            <th scope="col">Best</th>
            <th scope="col">Usually</th>
            <th scope="col">Varies</th>
            {laps.map(({ number, valid }) => (
              <th key={number} scope="col" data-invalid={!valid}>
                {number}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row, at) => (
            <tr key={rowName(row)}>
              <th scope="row">
                {rowName(row)}{' '}
                {row.corner !== null && row.corner > 0 && (
                  <small>{formatPlace(track, row.part[0])}</small>
                )}
              </th>
              <td>{row.best === null ? '' : time(row, row.best.seconds)}</td>
              <td className="corners__loss" style={strength(row, row.usual)}>
                {row.usual === null ? '' : formatSigned(row.usual, 2)}
              </td>
              <td>{row.spread?.toFixed(2)}</td>
              {row.losses.map((loss, i) => {
                const { number, valid } = laps[i]!;
                const isBest = row.best?.lap === number;
                const text = isBest ? 'Best' : lost(loss);

                return (
                  <td
                    key={number}
                    className="corners__loss"
                    data-invalid={!valid}
                    style={valid ? strength(row, loss) : undefined}
                  >
                    {!Number.isNaN(loss) && (
                      <button
                        type="button"
                        className={isBest ? 'best' : undefined}
                        data-cell={`${at}-${i}`}
                        tabIndex={`${at}-${i}` === reached ? 0 : -1}
                        aria-label={`Lap ${number}, ${nameInWords(row)}, ${text}`}
                        onFocus={() => setStop(`${at}-${i}`)}
                        onClick={() => open(row, number)}
                      >
                        {text}
                      </button>
                    )}
                  </td>
                );
              })}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

const nameInWords = ({ corner }: CornerRow) =>
  corner === null ? 'whole lap' : corner === 0 ? 'line to corner 1' : `corner ${corner}`;

const time = ({ corner }: CornerRow, seconds: number) =>
  corner === null ? formatLapTime(seconds * 1000) : seconds.toFixed(3);

/** Nobody reads the hundredths of a pit stop. */
const lost = (seconds: number) => formatSigned(seconds, Math.abs(seconds) < 9.995 ? 2 : 0);

/** A whole lap would nearly always have the full colour, which says nothing. */
const strength = ({ corner }: CornerRow, seconds: number | null) =>
  corner === null || seconds === null || Number.isNaN(seconds)
    ? undefined
    : ({ '--strength': Math.min(1, Math.max(0, seconds) / FULL_COLOUR_SECONDS) } as CSSProperties);
