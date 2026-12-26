import type { Size } from './catalogue';

/**
 * How the charts of a tab share the window: one chart, or several panes beside or above each other.
 *
 * Panes are told apart by being the same object and not by a place in the tree, so what a person drags
 * is still the right one after the tree has changed. Every function here returns a new tree, or the
 * same one when the pane is no longer in it.
 */
export type Pane = ChartPane | SplitPane;

export interface ChartPane {
  readonly chart: string;
  /** The parts of the chart to show, in this order. As usual when this is absent. */
  readonly show?: readonly string[];
}

export interface SplitPane {
  readonly split: 'row' | 'column';
  /** Two or more, and never split in the same direction themselves. */
  readonly parts: readonly Part[];
}

export interface Part {
  /** The share of the room. All of them together are 1. */
  readonly size: number;
  readonly pane: Pane;
}

export type Side = 'left' | 'right' | 'top' | 'bottom';

const isSplit = (pane: Pane): pane is SplitPane => 'split' in pane;

/**
 * Divides the room between two or more parts by their sizes, which can be in anything.
 *
 * What is already split in the same direction becomes parts of this one.
 */
export function splitOf(direction: SplitPane['split'], all: readonly Part[]): SplitPane {
  const parts = all.flatMap(({ size, pane }): readonly Part[] =>
    isSplit(pane) && pane.split === direction
      ? pane.parts.map((inner) => ({ size: size * inner.size, pane: inner.pane }))
      : [{ size, pane }],
  );
  const total = parts.reduce((sum, { size }) => sum + size, 0);
  return { split: direction, parts: parts.map((part) => ({ ...part, size: part.size / total })) };
}

/** Changes some panes, and tidies up what is left around them. Null means that it goes away. */
function rebuild(pane: Pane, change: (pane: Pane) => Pane | null): Pane | null {
  const changed = change(pane);
  if (changed !== pane || !isSplit(pane)) {
    return changed;
  }

  const parts = pane.parts.flatMap((part): readonly Part[] => {
    const next = rebuild(part.pane, change);
    if (next === null) {
      return [];
    }

    return [next === part.pane ? part : { size: part.size, pane: next }];
  });

  if (parts.length === pane.parts.length && parts.every((part, i) => part === pane.parts[i])) {
    return pane;
  }

  return parts.length < 2 ? (parts[0]?.pane ?? null) : splitOf(pane.split, parts);
}

export function replace(root: Pane, target: Pane, pane: Pane): Pane {
  return rebuild(root, (each) => (each === target ? pane : each))!;
}

/** Null when it was the last one. */
export function remove(root: Pane, target: Pane): Pane | null {
  return rebuild(root, (each) => (each === target ? null : each));
}

/** Gives a new pane half of the room of another one, on this side of it. */
export function placeBeside(root: Pane, target: Pane, side: Side, pane: Pane): Pane {
  const first = side === 'left' || side === 'top';
  const both = first ? [pane, target] : [target, pane];

  return replace(
    root,
    target,
    splitOf(
      side === 'left' || side === 'right' ? 'row' : 'column',
      both.map((each) => ({ size: 0.5, pane: each })),
    ),
  );
}

export function swap(root: Pane, one: ChartPane, other: ChartPane): Pane {
  const charts = chartsOf(root);
  if (!charts.includes(one) || !charts.includes(other)) {
    return root;
  }

  return rebuild(root, (each) => (each === one ? other : each === other ? one : each))!;
}

export function moveBeside(root: Pane, pane: ChartPane, target: Pane, side: Side): Pane {
  if (pane === target || !chartsOf(root).includes(pane)) {
    return root;
  }

  // The old place only goes when the new one is there, so that what is around it keeps its size.
  const old: ChartPane = { chart: '' };
  const without = replace(root, pane, old);
  const placed = placeBeside(without, target === root ? without : target, side, pane);
  return placed === without ? root : remove(placed, old)!;
}

/**
 * Moves a chart one step to a side, for the keyboard. `neighbour` is the nearest chart there.
 *
 * It goes to that side of the pane it shares its room with. When it is there already, it goes past
 * its neighbour, and without one along the edge of everything. So every arrangement can be reached.
 */
export function step(root: Pane, pane: ChartPane, side: Side, neighbour: ChartPane | null): Pane {
  const around = splitAround(root, pane);
  if (around === null) {
    return root;
  }

  const direction = side === 'left' || side === 'right' ? 'row' : 'column';
  if (around.split !== direction) {
    const at = around.parts.findIndex((part) => part.pane === pane);
    return moveBeside(root, pane, around.parts[at === 0 ? 1 : at - 1]!.pane, side);
  }

  // It is at the edge of everything already.
  return neighbour === null && around === root
    ? root
    : moveBeside(root, pane, neighbour ?? root, side);
}

function splitAround(root: Pane, pane: Pane): SplitPane | null {
  if (!isSplit(root)) {
    return null;
  }

  return root.parts.some((part) => part.pane === pane)
    ? root
    : (root.parts.map((part) => splitAround(part.pane, pane)).find((found) => found !== null) ??
        null);
}

const isAlike = (one: ChartPane, other: ChartPane) =>
  one.chart === other.chart && one.show?.join('\n') === other.show?.join('\n');

/** The same tree with the charts of another one where they are alike, so that they are still the same panes. */
export function keepCharts(pane: Pane, from: Pane | null): Pane {
  const old = [...chartsOf(from)];
  return rebuild(pane, (each) => {
    if (isSplit(each)) {
      return each;
    }

    const at = old.findIndex((pane) => isAlike(pane, each));
    return at < 0 ? each : old.splice(at, 1)[0]!;
  })!;
}

/** Divides the room of a split pane again, by these sizes. */
export function resize(root: Pane, target: SplitPane, sizes: readonly number[]): Pane {
  return replace(
    root,
    target,
    splitOf(
      target.split,
      target.parts.map(({ pane }, i) => ({ size: sizes[i]!, pane })),
    ),
  );
}

/** Every chart, in the order they are read. */
export function chartsOf(pane: Pane | null): readonly ChartPane[] {
  if (pane === null) {
    return [];
  }

  return isSplit(pane) ? pane.parts.flatMap((part) => chartsOf(part.pane)) : [pane];
}

/** The least room that all its charts can be read in. */
export function leastSize(pane: Pane, of: (pane: ChartPane) => Size): Size {
  if (!isSplit(pane)) {
    return of(pane);
  }

  const sizes = pane.parts.map((part) => leastSize(part.pane, of));
  const widths = sizes.map(({ width }) => width);
  const heights = sizes.map(({ height }) => height);
  const sum = (values: readonly number[]) => values.reduce((total, value) => total + value, 0);

  return pane.split === 'row'
    ? { width: sum(widths), height: Math.max(...heights) }
    : { width: Math.max(...widths), height: sum(heights) };
}

export const MOST_DEEP = 20;
export const MOST_CHARTS = 100;
const MOST_PARTS = 100;

/**
 * A pane from outside, such as storage or a file. Null when it is not one.
 *
 * A chart that nobody knows is still a pane: it may be from a newer version. So may a part of one.
 */
export function readPane(value: unknown): Pane | null {
  const pane = read(value, 0);
  return pane !== null && chartsOf(pane).length <= MOST_CHARTS ? pane : null;
}

function read(value: unknown, depth: number): Pane | null {
  if (typeof value !== 'object' || value === null || depth > MOST_DEEP) {
    return null;
  }

  const { chart, show, split: direction, parts } = value as Record<string, unknown>;
  if (typeof chart === 'string') {
    return Array.isArray(show) &&
      show.length > 0 &&
      show.length <= MOST_PARTS &&
      show.every((part) => typeof part === 'string')
      ? { chart, show }
      : { chart };
  }

  if (
    (direction !== 'row' && direction !== 'column') ||
    !Array.isArray(parts) ||
    parts.length < 2
  ) {
    return null;
  }

  const inside = parts.map((part: { size?: unknown; pane?: unknown } | null): Part | null => {
    const size = part?.size;
    const pane = read(part?.pane, depth + 1);
    return pane !== null && typeof size === 'number' && size > 0 && Number.isFinite(size)
      ? { size, pane }
      : null;
  });

  return inside.every((part) => part !== null) ? splitOf(direction, inside) : null;
}
