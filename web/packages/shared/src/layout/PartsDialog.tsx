import { useEffect, useId, useLayoutEffect, useRef, useState, type RefObject } from 'react';
import type { ShownChart } from './catalogue';
import { chosenParts, withHidden, type ChartPart } from './parts';

/** From the edges of the window, and from the chart. */
const SPACE = 8;

/**
 * What is in one chart, to show, hide and move. The chart changes at once, so the list goes beside it
 * where there is room.
 */
export function PartsDialog({
  chart,
  show,
  beside,
  onShow,
  onClose,
}: {
  chart: ShownChart;
  /** What has been chosen so far. */
  show: readonly string[] | undefined;
  beside: RefObject<HTMLElement | null>;
  /** With nothing, the chart is as it was made. `what` is the same for changes to undo together. */
  onShow: (show: readonly string[] | undefined, what?: string) => void;
  onClose: () => void;
}) {
  const { name, parts, usual, useAbsent } = chart;
  const absent = useAbsent();
  const shown = chosenParts(chart, show) ?? usual;
  const list = withHidden(parts, shown);
  const isFixed = (id: string) => parts.find((part) => part.id === id)?.fixed === true;
  const free = shown.filter((id) => !isFixed(id));

  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useId();
  const [said, setSaid] = useState('');
  useLayoutEffect(() => {
    const box = dialog.current!;
    box.showModal();
    const { left, right, top } = beside.current!.getBoundingClientRect();
    const { width, height } = box.getBoundingClientRect();
    const x =
      right + SPACE + width + SPACE <= window.innerWidth
        ? right + SPACE
        : left - SPACE - width >= SPACE
          ? left - SPACE - width
          : window.innerWidth - width - SPACE;
    box.style.left = `${Math.max(0, x)}px`;
    box.style.top = `${Math.max(SPACE, Math.min(top, window.innerHeight - height - SPACE))}px`;
  }, [beside]);

  /** The button that was just used. Its row is somewhere else now, and that takes the keyboard away. */
  const usedRef = useRef<string | null>(null);
  useEffect(() => {
    if (usedRef.current !== null) {
      dialog.current!.querySelector<HTMLElement>(`[data-move="${usedRef.current}"]`)?.focus();
      usedRef.current = null;
    }
  });

  /** What this version does not know stays. The layout can come from a newer one. */
  const unknown = (show ?? []).filter((id) => !parts.some((part) => part.id === id));
  const change = (ids: readonly string[], what?: string) => onShow([...ids, ...unknown], what);
  const toggle = ({ id }: ChartPart) =>
    change(list.map((part) => part.id).filter((each) => shown.includes(each) !== (each === id)));
  const move = ({ id, name: moved }: ChartPart, by: 1 | -1) => {
    const from = free.indexOf(id);
    const to = from + by;
    if (to < 0 || to >= free.length) {
      return;
    }

    usedRef.current = `${id} ${by}`;
    setSaid(`${moved}, ${to + 1} of ${free.length}`);
    change(
      [...shown.filter(isFixed), ...free.toSpliced(from, 1).toSpliced(to, 0, id)],
      `order ${chart.id}`,
    );
  };

  return (
    <dialog
      ref={dialog}
      className="parts"
      aria-labelledby={heading}
      {...{ closedby: 'any' }}
      onClose={onClose}
    >
      <div className="parts__bar">
        <h2 id={heading}>What to show in {name}</h2>
        <button type="button" className="button" onClick={() => dialog.current!.close()}>
          Close
        </button>
      </div>
      <ul>
        {list.map((part) => (
          <PartRow
            key={part.id}
            part={part}
            isShown={shown.includes(part.id)}
            isLast={shown.length === 1}
            absent={absent.get(part.id)}
            at={free.length > 1 ? free.indexOf(part.id) : -1}
            of={free.length}
            onToggle={() => toggle(part)}
            onMove={(by) => move(part, by)}
          />
        ))}
      </ul>
      <div className="parts__bar">
        <button
          type="button"
          className="button"
          // Not disabled, which would take the keyboard away when it is used.
          aria-disabled={show === undefined}
          onClick={() => {
            if (show !== undefined) {
              onShow(undefined);
              setSaid('As it was made');
            }
          }}
        >
          Back to the original
        </button>
        <span className="visually-hidden" role="status">
          {said}
        </span>
      </div>
    </dialog>
  );
}

function PartRow({
  part: { id, name, always },
  isShown,
  isLast,
  absent,
  at,
  of,
  onToggle,
  onMove,
}: {
  part: ChartPart;
  isShown: boolean;
  isLast: boolean;
  /** Why there is nothing to show for it just now. */
  absent: string | undefined;
  /** Its place among those that can be moved. Below zero when it cannot be. */
  at: number;
  of: number;
  onToggle: () => void;
  onMove: (by: 1 | -1) => void;
}) {
  return (
    <li>
      <label>
        <input
          type="checkbox"
          checked={isShown}
          // Something has to be left of the chart.
          disabled={always === true || (isShown && isLast)}
          onChange={onToggle}
        />
        <span>
          {name}
          {absent !== undefined && <small>{absent}</small>}
        </span>
      </label>
      {at >= 0 &&
        ([-1, 1] as const).map((by) => {
          const label = `Move ${by < 0 ? 'up' : 'down'}`;
          return (
            <button
              key={by}
              type="button"
              data-move={`${id} ${by}`}
              aria-label={`${label}: ${name}`}
              title={label}
              // Not disabled, which would take the keyboard away at the top and the bottom.
              aria-disabled={at + by < 0 || at + by >= of}
              onClick={() => onMove(by)}
            >
              <svg viewBox="0 0 16 16" aria-hidden="true">
                <path d={by < 0 ? 'M3 10.5l5-5 5 5' : 'M3 5.5l5 5 5-5'} />
              </svg>
            </button>
          );
        })}
    </li>
  );
}
