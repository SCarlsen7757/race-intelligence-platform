import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { chartsOf, placeBeside, type Pane } from './pane';
import { TabStore, type ReadyTab } from './TabStore';

const A: Pane = { chart: 'a' };
const B: Pane = { chart: 'b' };
const READY: readonly ReadyTab[] = [
  { id: 'race', name: 'Race', pane: A },
  { id: 'car', name: 'Car', pane: B },
];
const KEY = 'layout:game:live:';

const open = (ready = READY) => new TabStore(KEY, ready);
const names = (store: TabStore) => store.get().tabs.map(({ name }) => name);
const tab = (store: TabStore, id: string) => store.get().tabs.find((it) => it.id === id)!;

/** Two windows on the same browser. Each is told what the other one saves, as a browser does. */
function windows() {
  const stores = [open(), open()] as const;
  stores.forEach((store) => store.subscribe(() => undefined));
  const from = (act: () => void) => {
    const before = { ...localStorage };
    act();
    for (const key of new Set([...Object.keys(before), ...Object.keys(localStorage)])) {
      const newValue = localStorage.getItem(key);
      if (newValue !== (before[key] ?? null)) {
        window.dispatchEvent(new StorageEvent('storage', { key, newValue }));
      }
    }
  };

  return { stores, from };
}

beforeEach(() => localStorage.clear());
afterEach(() => vi.restoreAllMocks());

describe('tabs', () => {
  it('have an id that an address cannot take for a number', () => {
    vi.spyOn(crypto, 'getRandomValues').mockImplementation((bytes) => {
      (bytes as unknown as Uint8Array).set([0x12, 0x34, 0xe5, 0x67, 0x89, 0x01]);
      return bytes;
    });

    expect(Number(open().add('Mine', A))).toBeNaN();
  });

  it('begin as the ones that come with the dashboard, and those are not saved', () => {
    expect(names(open())).toEqual(['Race', 'Car']);
    expect(localStorage).toHaveLength(0);
  });

  it('are the same when the page is opened again', () => {
    const store = open();
    const id = store.add('Mine', null);
    store.change(id, { pane: B });
    store.change('race', { name: 'Start' });
    store.shift(id, -1);

    expect(names(store)).toEqual(['Start', 'Mine', 'Car']);
    expect(open().get().tabs).toEqual(store.get().tabs);
    expect(tab(open(), id)).toMatchObject({ pane: B, ready: null });
  });

  it('get what is new in a later version, unless the charts have been changed', () => {
    open().shift('race', 1);
    open().change('car', { pane: A });
    const later = open([
      { id: 'race', name: 'Race', pane: B },
      { id: 'car', name: 'Car', pane: B },
    ]);

    expect(tab(later, 'race')).toMatchObject({ pane: B, changed: false });
    expect(tab(later, 'car')).toMatchObject({ pane: A, changed: true });
  });

  it('can be deleted, and those from the dashboard come back as they were', () => {
    const store = open();
    const id = store.add('Mine', A);
    store.change('car', { name: 'My car' });
    store.delete(id);
    store.delete('car');

    expect(names(store)).toEqual(['Race']);
    expect(names(open())).toEqual(['Race']);
    expect(store.get().deleted.map((ready) => ready.id)).toEqual(['car']);

    store.restore('car');
    expect(names(store)).toEqual(['Race', 'My car']);
    store.reset('car');
    expect(names(store)).toEqual(['Race', 'Car']);
    expect(localStorage).toHaveLength(0);
  });

  it('are never none', () => {
    const store = open();
    store.delete('race');
    store.delete('car');
    expect(names(store)).toEqual(['Race']);
  });

  it('never land in the place of one that cannot be seen', () => {
    const store = open([
      { id: 'race', name: 'Race', pane: A },
      { id: 'laps', name: 'Laps', pane: A },
      { id: 'pace', name: 'Pace', pane: A },
      { id: 'car', name: 'Car', pane: A },
    ]);
    // Laps is not shown here.
    const shown = () => store.get().tabs.filter(({ id }) => id !== 'laps');
    store.shift('car', -1, shown());
    expect(names(store)).toEqual(['Race', 'Laps', 'Car', 'Pace']);

    store.delete('laps');
    store.shift('car', -1);
    store.shift('car', 1);
    expect(names(store)).toEqual(['Race', 'Car', 'Pace']);
    store.restore('laps');
    store.shift('race', 1);
    store.shift('race', 1);
    expect(names(store)).toHaveLength(4);
    expect(new Set(store.get().tabs.map(({ order }) => order)).size).toBe(4);
  });

  it('land beside one that is deleted, and not in its place', () => {
    const store = open([
      { id: 'race', name: 'Race', pane: A },
      { id: 'laps', name: 'Laps', pane: A },
      { id: 'pace', name: 'Pace', pane: A },
      { id: 'car', name: 'Car', pane: A },
    ]);
    store.delete('laps');
    store.shift('car', -1);
    // Between Race and Pace is where Laps was.
    store.restore('laps');
    expect(names(store)).toEqual(['Race', 'Laps', 'Car', 'Pace']);
    expect(tab(store, 'car').order).toBe(1.5);
  });

  it('can be moved past two that have the same place', () => {
    localStorage.setItem(`${KEY}car`, JSON.stringify({ version: 1, order: 1 }));
    localStorage.setItem(`${KEY}pace`, JSON.stringify({ version: 1, order: 1 }));
    // From a later version.
    localStorage.setItem(`${KEY}laps`, '{"version":9}');
    const store = open([
      { id: 'race', name: 'Race', pane: A },
      { id: 'car', name: 'Car', pane: A },
      { id: 'pace', name: 'Pace', pane: A },
      { id: 'laps', name: 'Laps', pane: A },
    ]);
    store.shift('race', 1);
    expect(names(store)).toEqual(['Car', 'Race', 'Pace', 'Laps']);
    expect(localStorage.getItem(`${KEY}laps`)).toBe('{"version":9}');
    // It is one change.
    expect(store.undo()).toBe('race');
    expect(names(store)).toEqual(['Race', 'Car', 'Pace', 'Laps']);
    expect(store.get().canUndo).toBe(false);
  });

  it('do not move past the ends', () => {
    const store = open();
    store.shift('race', -1);
    store.shift('car', 1);
    expect(names(store)).toEqual(['Race', 'Car']);
    expect(store.get().canUndo).toBe(false);
  });
});

describe('undo', () => {
  it('takes back every kind of change, the last one first', () => {
    const store = open();
    const before = [store.get().tabs];
    const did = (act: () => unknown) => {
      act();
      before.push(store.get().tabs);
    };
    did(() => store.change('race', { pane: B }));
    did(() => store.add('Mine', A));
    did(() => store.shift('car', -1));
    did(() => store.delete('race'));
    did(() => store.restore('race'));
    did(() => store.reset('race'));

    before.pop();
    while (before.length > 0) {
      store.undo();
      expect(store.get().tabs).toEqual(before.pop());
    }
    expect(store.undo()).toBeNull();
    expect(localStorage).toHaveLength(0);
  });

  it('takes back a held key at once', () => {
    const store = open();
    store.change('race', { pane: B }, 'resize');
    store.change('race', { pane: A }, 'resize');
    store.change('race', { pane: B }, 'resize');

    expect(store.undo()).toBe('race');
    expect(tab(store, 'race').changed).toBe(false);
  });
});

describe('cancel', () => {
  it('takes back everything since Edit was pressed, and nothing from before', () => {
    const store = open();
    const mine = store.add('Mine', A);
    store.change('car', { name: 'My car' });
    const before = store.get();

    store.begin();
    store.change('race', { pane: B });
    store.change('race', { name: 'Start' });
    store.change('car', { pane: A });
    store.shift('car', -1);
    store.delete(mine);
    store.add('Another', B);
    store.cancel();

    expect(store.get()).toEqual(before);
    expect(open().get().tabs).toEqual(before.tabs);
    // What was done earlier can still be undone.
    expect(store.undo()).toBe('car');
    expect(names(store)).toEqual(['Race', 'Car', 'Mine']);
  });

  it('also brings back what was undone from before Edit', () => {
    const store = open();
    store.change('race', { name: 'Start' });
    store.begin();
    store.undo();
    store.cancel();
    expect(names(store)).toEqual(['Start', 'Car']);
    expect(store.undo()).toBe('race');
  });

  it('is over when it is done', () => {
    const store = open();
    store.begin();
    store.change('race', { name: 'Start' });
    store.finish();
    store.cancel();
    expect(names(store)).toEqual(['Start', 'Car']);
  });

  it('leaves alone what another window has changed since', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    one.begin();
    from(() => one.change('race', { name: 'Mine' }));
    from(() => one.change('car', { name: 'Mine too' }));
    from(() => other.change('race', { name: 'Theirs' }));
    from(() => one.change('race', { pane: B }));
    from(() => one.cancel());

    expect(names(one)).toEqual(['Theirs', 'Car']);
    expect(tab(one, 'race').pane).toEqual(A);
    expect(names(other)).toEqual(['Theirs', 'Car']);
  });
});

describe('cancel, when it is close', () => {
  it('does not write over what another window saved a moment ago', () => {
    const [one, other] = [open(), open()];
    one.begin();
    one.change('race', { name: 'Mine' });
    one.change('car', { name: 'Mine too' });
    // Nobody has been told of this yet.
    other.change('race', { name: 'Theirs' });
    one.cancel();

    expect(names(one)).toEqual(['Theirs', 'Car']);
    expect(names(open())).toEqual(['Theirs', 'Car']);
  });

  it('takes away what was added first, so that there is room for what comes back', () => {
    const store = open();
    const large = store.add('L'.repeat(100), A);
    const set = Storage.prototype.setItem;
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(function (this: Storage, key, text) {
      if (this.length > 0 && !(key in this)) {
        throw new DOMException('', 'QuotaExceededError');
      }
      set.call(this, key, text);
    });
    store.begin();
    store.delete(large);
    store.add('Another', B);
    store.cancel();

    expect(store.get().problem).toBeNull();
    expect(names(open())).toEqual(['Race', 'Car', 'L'.repeat(100)]);
  });
});

describe('two windows', () => {
  it('see what the other one does, and neither loses a tab', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    // Both at the same moment, before either has heard of the other.
    from(() => {
      one.add('One', A);
      other.add('Other', B);
    });

    expect(names(one).toSorted()).toEqual(['Car', 'One', 'Other', 'Race']);
    expect(names(other)).toEqual(names(one));
    expect(names(open())).toEqual(names(one));
  });

  it('agree on the last change to the same tab, and only undo their own', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    one.change('race', { name: 'First' });
    one.change('car', { name: 'Mine' });
    from(() => other.change('race', { name: 'Second' }));

    expect(names(one)).toEqual(['Second', 'Mine']);
    expect(one.undo()).toBe('car');
    expect(one.undo()).toBeNull();
    expect(names(one)).toEqual(['Second', 'Car']);
  });
});

describe('two windows on the same tab', () => {
  it('end with the same one when both change it at once', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    // Each is told of the first change after the second one was made.
    from(() => {
      one.change('race', { name: 'First' });
      const late = localStorage.getItem(`${KEY}race`);
      other.change('race', { name: 'Second' });
      window.dispatchEvent(new StorageEvent('storage', { key: `${KEY}race`, newValue: late }));
    });

    expect(names(one)).toEqual(['Second', 'Car']);
    expect(names(other)).toEqual(['Second', 'Car']);
    expect(other.get().canUndo).toBe(true);
  });

  it('keep hold of the charts that are still there', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    from(() => one.change('race', { pane: placeBeside(A, A, 'right', B) }));
    const held = chartsOf(tab(one, 'race').pane)[1];
    from(() => other.change('race', { pane: B }));

    expect(tab(one, 'race').pane).toBe(held);
  });

  it('cannot bring back one that the other has deleted', () => {
    const { stores, from } = windows();
    const [one, other] = stores;
    let id = '';
    from(() => (id = one.add('Mine', A)));
    from(() => other.delete(id));
    one.change(id, { name: 'Still here' });

    expect(names(one)).toEqual(['Race', 'Car']);
    expect(localStorage).toHaveLength(0);
  });
});

it('refuses what could not be read again, and says so', () => {
  const store = open();
  const many = Array.from({ length: 101 }).reduce<Pane>(
    (pane) => placeBeside(pane, pane, 'right', { chart: 'x' }),
    A,
  );
  store.change('race', { pane: many });

  expect(tab(store, 'race').pane).toBe(A);
  expect(store.get().problem).toMatch(/no room for more charts/);
});

describe('what goes wrong with the saving', () => {
  it.each([
    ['QuotaExceededError', /no more room/],
    ['SecurityError', /not allow saving/],
  ])('is said, and the change stays in the window: %s', (name, words) => {
    const store = open();
    const set = vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('', name);
    });
    store.change('race', { name: 'Start' });

    expect(store.get().problem).toMatch(words);
    expect(names(store)).toEqual(['Start', 'Car']);

    // There is room again, and then the first one is not forgotten.
    set.mockRestore();
    store.change('car', { name: 'My car' });
    expect(store.get().problem).toBeNull();
    expect(names(open())).toEqual(['Start', 'My car']);
  });

  it('does not stop the page when storage cannot even be read', () => {
    vi.spyOn(globalThis, 'localStorage', 'get').mockImplementation(() => {
      throw new DOMException('', 'SecurityError');
    });
    expect(names(open())).toEqual(['Race', 'Car']);
    expect(open().get().problem).toMatch(/not allow saving/);
  });

  it.each([
    ['not JSON', '{'],
    ['from a newer version', JSON.stringify({ version: 2, name: 'New', order: 3, pane: A })],
    ['a broken layout', JSON.stringify({ version: 1, name: 'Bad', order: 3, pane: { split: 1 } })],
    ['only half there', JSON.stringify({ version: 1, pane: A })],
    ['nothing at all', 'null'],
  ])('names a tab that is %s, and leaves it alone', (_name, text) => {
    localStorage.setItem(`${KEY}x`, text);
    localStorage.setItem('layout:game:stored:y', text);
    const store = open();

    expect(store.get().problem).toMatch(/^1 saved tab cannot be read/);
    store.change('race', { name: 'Start' });
    expect(names(store)).toEqual(['Start', 'Car']);
    expect(localStorage.getItem(`${KEY}x`)).toBe(text);
  });
});
