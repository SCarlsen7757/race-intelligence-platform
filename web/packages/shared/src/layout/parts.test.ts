import { describe, expect, it } from 'vitest';
import { chosenParts, leastTable, withHidden, type ChartPart } from './parts';

const part = (id: string, more: Partial<ChartPart> = {}): ChartPart => ({
  id,
  name: id,
  about: '',
  width: 100,
  ...more,
});
const TABLE = [part('a'), part('name', { always: true }), part('b'), part('c')];
const KINDS = [part('x', { fixed: true }), part('y', { fixed: true }), part('z')];

const chosen = (parts: readonly ChartPart[], show?: readonly string[]) =>
  chosenParts({ parts }, show);

describe('the parts of a chart', () => {
  it('are shown in the order that was chosen', () => {
    expect(chosen(TABLE, ['c', 'name', 'a'])).toEqual(['c', 'name', 'a']);
  });

  it('are as usual when nothing was chosen, or nothing that the chart has', () => {
    expect(chosen(TABLE)).toBeNull();
    expect(chosen(TABLE, ['gone'])).toBeNull();
    expect(chosenParts({}, ['a'])).toBeNull();
  });

  it('are put right when they come from a file', () => {
    // Said twice, not known, and without the one that is always there.
    expect(chosen(TABLE, ['b', 'gone', 'a', 'b'])).toEqual(['name', 'b', 'a']);
    expect(chosen(TABLE, ['a', 'c'])).toEqual(['a', 'name', 'c']);
    // The first two have a place of their own.
    expect(chosen(KINDS, ['z', 'y', 'x'])).toEqual(['x', 'y', 'z']);
  });

  it('that are hidden stay where they would be in the list', () => {
    const list = (...show: string[]) => withHidden(TABLE, show).map(({ id }) => id);
    expect(list('a', 'name', 'c')).toEqual(['a', 'name', 'b', 'c']);
    expect(list('c', 'name')).toEqual(['a', 'b', 'c', 'name']);
    expect(list('name')).toEqual(['a', 'name', 'b', 'c']);
  });

  it('decide how much room a table needs', () => {
    expect(leastTable(TABLE, 90)(['a', 'name', 'b'])).toEqual({ width: 268, height: 90 });
    expect(leastTable(TABLE, 90)(['name'])).toEqual({ width: 150, height: 90 });
  });
});
