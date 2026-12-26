import { describe, expect, it } from 'vitest';
import {
  chartsOf,
  keepCharts,
  leastSize,
  moveBeside,
  placeBeside,
  readPane,
  remove,
  replace,
  resize,
  step,
  swap,
  type ChartPane,
  type Pane,
  type SplitPane,
} from './pane';

const a: ChartPane = { chart: 'a' };
const b: ChartPane = { chart: 'b' };
const c: ChartPane = { chart: 'c' };
const d: ChartPane = { chart: 'd' };
const row = (...parts: [number, Pane][]): SplitPane => ({
  split: 'row',
  parts: parts.map(([size, pane]) => ({ size, pane })),
});
const column = (...parts: [number, Pane][]): SplitPane => ({ ...row(...parts), split: 'column' });

/** Such as "(a 50 | (b 25 / c 75) 50)". */
const text = (pane: Pane | null): string =>
  pane === null
    ? 'nothing'
    : 'chart' in pane
      ? pane.chart
      : `(${pane.parts
          .map((part) => `${text(part.pane)} ${Math.round(part.size * 100)}`)
          .join(pane.split === 'row' ? ' | ' : ' / ')})`;

describe('panes', () => {
  const root = row([0.5, a], [0.5, column([0.25, b], [0.75, c])]);

  it('are split on any side', () => {
    expect(text(placeBeside(a, a, 'right', b))).toBe('(a 50 | b 50)');
    expect(text(placeBeside(a, a, 'top', b))).toBe('(b 50 / a 50)');
    expect(text(placeBeside(root, b, 'left', d))).toBe('(a 50 | ((d 50 | b 50) 25 / c 75) 50)');
  });

  it('are not nested in the same direction, so every line moves only its neighbours', () => {
    expect(text(placeBeside(root, a, 'left', d))).toBe('(d 25 | a 25 | (b 25 / c 75) 50)');
    expect(text(placeBeside(root, c, 'bottom', d))).toBe('(a 50 | (b 25 / c 38 / d 38) 50)');
  });

  it('give their room to the others when they go', () => {
    expect(text(remove(root, b))).toBe('(a 50 | c 50)');
    expect(text(remove(root, a))).toBe('(b 25 / c 75)');
    expect(text(remove(row([0.2, a], [0.2, b], [0.6, c]), c))).toBe('(a 50 | b 50)');
    expect(remove(a, a)).toBeNull();
  });

  it('come together again when what was between them goes', () => {
    const deep = column([0.5, a], [0.5, row([0.5, b], [0.5, column([0.5, c], [0.5, d])])]);
    expect(text(remove(deep, b))).toBe('(a 50 / c 25 / d 25)');
  });

  it('change places, and can be moved to another side', () => {
    expect(text(swap(root, a, c))).toBe('(c 50 | (b 25 / a 75) 50)');
    expect(text(moveBeside(root, a, c, 'right'))).toBe('(b 25 / (c 50 | a 50) 75)');
    expect(text(moveBeside(root, b, c, 'bottom'))).toBe('(a 50 | (c 50 / b 50) 50)');
    expect(moveBeside(root, a, a, 'left')).toBe(root);
  });

  it('go to every side by keyboard, one step at a time', () => {
    // Round the one it shares its room with, past the neighbour, and along the edge of everything.
    expect(text(step(row([1, a], [1, b]), b, 'bottom', null))).toBe('(a 50 / b 50)');
    expect(text(step(column([1, a], [1, b]), a, 'left', null))).toBe('(a 50 | b 50)');
    expect(text(step(row([1, a], [1, b], [1, c]), a, 'right', b))).toBe('(b 25 | a 25 | c 50)');
    expect(text(step(root, b, 'right', a))).toBe('(a 50 | c 25 | b 25)');
    expect(text(step(root, c, 'bottom', null))).toBe('((a 50 | b 50) 50 / c 50)');
    expect(step(a, a, 'left', null)).toBe(a);
    const pair = row([1, a], [1, b]);
    expect(step(pair, a, 'left', null)).toBe(pair);
  });

  it('stay the same ones when the same tree is read again', () => {
    const again = readPane(JSON.parse(JSON.stringify(row([1, c], [1, a], [1, a], [1, d]))));
    const kept = chartsOf(keepCharts(again!, root));
    expect(kept[0]).toBe(c);
    expect(kept[1]).toBe(a);
    expect(kept[2]).not.toBe(a);
    expect(kept.map(({ chart }) => chart)).toEqual(['c', 'a', 'a', 'd']);

    // The same chart with other parts in it is another one.
    const chosen: ChartPane = { chart: 'a', show: ['x'] };
    const both = row([1, a], [1, chosen]);
    const [first, second] = chartsOf(
      keepCharts(row([1, { ...chosen }], [1, { chart: 'a' }]), both),
    );
    expect(first).toBe(chosen);
    expect(second).toBe(a);
  });

  it('are left alone when they are no longer there', () => {
    const gone = { ...a };
    expect(swap(root, gone, b)).toBe(root);
    expect(replace(root, gone, d)).toBe(root);
    expect(remove(root, gone)).toBe(root);
    expect(moveBeside(root, gone, b, 'left')).toBe(root);
    expect(moveBeside(root, a, { ...b }, 'left')).toBe(root);
    expect(resize(root, { ...root }, [1, 1])).toBe(root);
  });

  it('are sized in anything', () => {
    expect(text(resize(root, root, [300, 900]))).toBe('(a 25 | (b 25 / c 75) 75)');
  });

  it('need room for all their charts', () => {
    const of = ({ chart }: ChartPane) => ({ width: chart === 'a' ? 300 : 200, height: 100 });
    expect(leastSize(root, of)).toEqual({ width: 500, height: 200 });
  });

  it('are read in order', () => {
    expect(chartsOf(root)).toEqual([a, b, c]);
    expect(chartsOf(null)).toEqual([]);
  });
});

describe('a pane from outside', () => {
  it('is the same after being saved', () => {
    const root = row([0.5, a], [0.5, column([0.25, b], [0.75, c])]);
    expect(readPane(JSON.parse(JSON.stringify(root)))).toEqual(root);
  });

  it('gets its sizes put right, and keeps nothing else', () => {
    expect(text(readPane({ ...row([1, a], [3, b]), more: 1 }))).toBe('(a 25 | b 75)');
    expect(readPane({ chart: 'x', driver: 'Ada' })).toEqual({ chart: 'x' });
  });

  it('keeps what was chosen to show, when that is what it is', () => {
    expect(readPane({ chart: 'x', show: ['b', 'a'] })).toEqual({ chart: 'x', show: ['b', 'a'] });
    for (const show of [[], 'a', ['a', 1], null]) {
      expect(readPane({ chart: 'x', show })).toEqual({ chart: 'x' });
    }
  });

  it.each([
    ['nothing', null],
    ['a list', []],
    ['a split of one', row([1, a])],
    ['an unknown direction', { split: 'circle', parts: row([1, a], [1, b]).parts }],
    ['no room', row([0, a], [1, b])],
    ['a size that is not a number', row([NaN, a], [1, b])],
    ['a broken pane inside', { split: 'row', parts: [{ size: 1, pane: a }, null] }],
    [
      'no end to it',
      Array.from({ length: 30 }).reduce<Pane>(
        (pane) => column([1, a], [1, row([1, b], [1, pane])]),
        a,
      ),
    ],
  ])('is refused when it is %s', (_name, value) => {
    expect(readPane(value)).toBeNull();
  });
});
