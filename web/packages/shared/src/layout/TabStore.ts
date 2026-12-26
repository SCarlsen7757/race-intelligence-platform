import { keepCharts, readPane, type Pane } from './pane';

/** A tab that comes with the dashboard. */
export interface ReadyTab {
  /** Layouts and addresses have it, so it never changes. */
  readonly id: string;
  readonly name: string;
  readonly pane: Pane;
  /** A page of its own. It can be moved in the row, and nothing else. */
  readonly fixed?: true;
  /** How a phone shows it, as long as nobody has changed it: what is always there, and then one of these. */
  readonly phone?: {
    readonly always: readonly string[];
    readonly tabs: readonly { readonly name: string; readonly charts: readonly string[] }[];
  };
}

export interface Tab {
  readonly id: string;
  readonly name: string;
  readonly order: number;
  /** Null while there is nothing in it. */
  readonly pane: Pane | null;
  /** The one it began as. Null for a tab that somebody made. */
  readonly ready: ReadyTab | null;
  /** Whether it differs from the one it began as. */
  readonly changed: boolean;
  /** Whether only its place in the row can be changed. */
  readonly fixed: boolean;
}

export interface TabState {
  /** In the order of the row. There is always at least one. */
  readonly tabs: readonly Tab[];
  /** Tabs that come with the dashboard and have been deleted. */
  readonly deleted: readonly ReadyTab[];
  /** What is wrong with the saving. Null when all is well. */
  readonly problem: string | null;
  readonly canUndo: boolean;
}

export type TabChange = Partial<Pick<Tab, 'name' | 'order' | 'pane'>>;

/**
 * What is saved of one tab.
 *
 * Only what differs, for a tab that comes with the dashboard. So it still gets new charts from a new
 * version when somebody has only moved it.
 */
interface SavedTab extends TabChange {
  readonly version: typeof LAYOUT_VERSION;
  readonly deleted?: true;
}

interface Step {
  readonly id: string;
  /** Null when nothing was saved. */
  readonly before: SavedTab | null;
  readonly what: string;
  readonly at: number;
  /** What was added together has the same, and is undone together. */
  readonly together?: string;
  /** The tab that was on screen when this one was added. */
  readonly from?: string | undefined;
}

/** What it was like when Edit was pressed. */
interface Beginning {
  /** Every tab that this window has changed since. Null when nothing was saved of it. */
  readonly saved: Map<string, SavedTab | null>;
  steps: readonly Step[];
}

/** Of a pane, in this browser and in files. */
export const LAYOUT_VERSION = 1;
/** Of a tab, in letters. */
export const LONGEST_NAME = 40;
/** Changes of one kind that come this close are undone together, such as a held arrow key. */
const TOGETHER_MS = 1000;

function readSaved(text: string): SavedTab | null {
  try {
    const { version, name, order, pane, deleted } = JSON.parse(text) as Record<string, unknown>;
    const inside = pane == null ? null : readPane(pane);
    if (
      version !== LAYOUT_VERSION ||
      (name !== undefined && typeof name !== 'string') ||
      (order !== undefined && !Number.isFinite(order)) ||
      (pane != null && inside === null)
    ) {
      return null;
    }

    return {
      version,
      ...(name !== undefined && { name }),
      ...(order !== undefined && { order: order as number }),
      ...(pane !== undefined && { pane: inside }),
      ...(deleted === true && { deleted }),
    };
  } catch {
    return null;
  }
}

/**
 * Short, and as good as never the same twice. `randomUUID` does not work over plain HTTP.
 *
 * Begins with a letter. In an address, one like 1234e567 would be read as a number.
 */
function newId(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(6));
  return `t${Array.from(bytes, (byte) => byte.toString(16).padStart(2, '0')).join('')}`;
}

/**
 * The tabs of one kind of screen, kept in this browser.
 *
 * Every tab is saved by itself, together with its place in the row. So two windows that change or add
 * different tabs cannot overwrite each other, and in the same tab the last change counts.
 */
export class TabStore {
  private readonly listeners = new Set<() => void>();
  private readonly saved = new Map<string, SavedTab>();
  /** Tabs that this version cannot read. They are left as they are. */
  private readonly unreadable = new Set<string>();
  /** Changes that are only in this window, because the browser would not save them. */
  private readonly unsaved = new Set<string>();
  private failure: string | null = null;
  private steps: Step[] = [];
  private beginning: Beginning | null = null;
  /** Every tab in the order of the row, also those that are deleted. */
  private row: readonly Tab[] = [];
  private state: TabState;

  /** `prefix` is what the keys in the browser's storage begin with. */
  constructor(
    private readonly prefix: string,
    private readonly ready: readonly ReadyTab[],
  ) {
    this.readAll();
    this.state = this.work();
  }

  readonly subscribe = (listener: () => void): (() => void) => {
    if (this.listeners.size === 0) {
      window.addEventListener('storage', this.onStorage);
    }

    this.listeners.add(listener);
    return () => {
      this.listeners.delete(listener);
      if (this.listeners.size === 0) {
        window.removeEventListener('storage', this.onStorage);
      }
    };
  };

  readonly get = (): TabState => this.state;

  /** `what` names the kind of change, so that many small ones are undone together. */
  change(id: string, change: TabChange, what = ''): void {
    if (!this.state.tabs.some((tab) => tab.id === id)) {
      // Another window has just deleted it.
      return;
    }

    if (change.pane != null && readPane(change.pane) === null) {
      this.failure = 'There is no room for more charts in this tab.';
      this.tell();
      return;
    }

    this.write(id, { ...this.saved.get(id), ...change, version: LAYOUT_VERSION }, what);
  }

  /** Puts a tab last in the row. `from` is the one on screen, to go back to when this is undone. */
  add(name: string, pane: Pane | null, from?: string): string {
    return this.addAll([{ name, pane }], from)[0]!;
  }

  /** As one change. */
  addAll(tabs: readonly Pick<Tab, 'name' | 'pane'>[], from?: string): readonly string[] {
    const together = newId();
    return tabs.map(({ name, pane }) => {
      const id = newId();
      // Two windows can add one at the same moment, and two in the same place could not be moved.
      const order = Math.max(...this.state.tabs.map((tab) => tab.order)) + 1 + Math.random() / 2;
      this.write(id, { version: LAYOUT_VERSION, name, order, pane }, '', { together, from });
      return id;
    });
  }

  /** One that comes with the dashboard is only hidden, with its changes. */
  delete(id: string): void {
    this.write(
      id,
      this.readyTab(id) === null
        ? null
        : { ...this.saved.get(id), version: LAYOUT_VERSION, deleted: true },
    );
  }

  restore(id: string): void {
    const saved: { -readonly [Key in keyof SavedTab]: SavedTab[Key] } = {
      ...this.saved.get(id),
      version: LAYOUT_VERSION,
    };
    delete saved.deleted;
    this.write(id, Object.keys(saved).length > 1 ? saved : null);
  }

  /** Back to how it came with the dashboard, but in the same place. */
  reset(id: string): void {
    const order = this.saved.get(id)?.order;
    this.write(id, order === undefined ? null : { version: LAYOUT_VERSION, order });
  }

  /** Moves a tab past its neighbour among these, which are the ones that can be seen. */
  shift(id: string, by: -1 | 1, tabs: readonly Tab[] = this.state.tabs): void {
    const at = tabs.findIndex((tab) => tab.id === id);
    const next = tabs[at + by];
    if (at < 0 || next === undefined) {
      return;
    }

    // Just past it, and not in the place of one that cannot be seen now.
    const others = this.row.filter((tab) => tab.id !== id);
    const nextAt = others.findIndex((tab) => tab.id === next.id);
    const beyond = others[nextAt + by];
    const order = beyond === undefined ? next.order + by : (next.order + beyond.order) / 2;
    if (order !== next.order && order !== beyond?.order) {
      this.change(id, { order }, 'shift');
      return;
    }

    // There is no place between two that have the same one, which two windows can bring about.
    const together = newId();
    const row = others.toSpliced(by > 0 ? nextAt + 1 : nextAt, 0, tabs[at]!);
    for (const [i, tab] of row.entries()) {
      // One that cannot be read would be lost, and that is worse than a wrong place.
      if (!this.unreadable.has(tab.id)) {
        const saved = { ...this.saved.get(tab.id), version: LAYOUT_VERSION, order: i } as const;
        this.write(tab.id, saved, '', { together, from: id });
      }
    }
  }

  /** Takes back the last change made in this window, and says which tab to look at. */
  undo(): string | null {
    const step = this.steps.pop();
    if (step === undefined) {
      return null;
    }

    this.put(step.id, step.before);
    return step.together !== undefined && this.steps.at(-1)?.together === step.together
      ? this.undo()
      : (step.from ?? step.id);
  }

  /** From here on, everything can be taken back at once. Does nothing when it can already. */
  begin(): void {
    this.beginning ??= { saved: new Map(), steps: [...this.steps] };
  }

  /** Keeps what was changed since the beginning. */
  finish(): void {
    this.beginning = null;
  }

  /** Takes back what this window has changed since the beginning. What another one did stays. */
  cancel(): void {
    const { beginning } = this;
    if (beginning === null) {
      return;
    }

    // Another window can have saved a moment ago, and the word of that is still on its way.
    [...beginning.saved.keys()].filter((id) => !this.unsaved.has(id)).forEach(this.hear);
    this.beginning = null;
    this.steps = [...beginning.steps];
    for (const [id, saved] of beginning.saved) {
      this.keep(id, saved);
    }
    this.save();
    this.tell();
  }

  private readyTab(id: string): ReadyTab | null {
    return this.ready.find((tab) => tab.id === id) ?? null;
  }

  private write(
    id: string,
    saved: SavedTab | null,
    what = '',
    added: Pick<Step, 'together' | 'from'> = {},
  ): void {
    const last = this.steps.at(-1);
    const now = Date.now();
    if (what !== '' && last?.id === id && last.what === what && now - last.at < TOGETHER_MS) {
      this.steps[this.steps.length - 1] = { ...last, at: now };
    } else {
      this.steps.push({ id, before: this.saved.get(id) ?? null, what, at: now, ...added });
    }

    this.put(id, saved);
  }

  private put(id: string, saved: SavedTab | null): void {
    if (this.beginning?.saved.has(id) === false) {
      this.beginning.saved.set(id, this.saved.get(id) ?? null);
    }
    this.keep(id, saved);
    this.save();
    this.tell();
  }

  private keep(id: string, saved: SavedTab | null): void {
    if (saved === null) {
      this.saved.delete(id);
    } else {
      this.saved.set(id, saved);
    }

    this.unreadable.delete(id);
    this.unsaved.add(id);
  }

  /** Also what could not be saved before, because there may be room now. */
  private save(): void {
    this.failure = null;
    // What is gone first, which makes room for the others.
    const gone = (id: string) => !this.saved.has(id);
    for (const id of [...this.unsaved].sort((a, b) => Number(gone(b)) - Number(gone(a)))) {
      const saved = this.saved.get(id);
      try {
        if (saved === undefined) {
          localStorage.removeItem(this.prefix + id);
        } else {
          localStorage.setItem(this.prefix + id, JSON.stringify(saved));
        }
        this.unsaved.delete(id);
      } catch (error) {
        this.failure =
          error instanceof DOMException && error.name === 'QuotaExceededError'
            ? 'The browser has no more room, so the last changes are only in this window.'
            : 'The browser does not allow saving, so changes are only in this window.';
      }
    }
  }

  private readAll(): void {
    this.saved.clear();
    this.unreadable.clear();
    try {
      for (const key of Object.keys(localStorage)) {
        if (key.startsWith(this.prefix)) {
          this.read(key.slice(this.prefix.length), localStorage.getItem(key));
        }
      }
    } catch {
      this.failure = 'The browser does not allow saving, so changes are only in this window.';
    }
  }

  private read(id: string, text: string | null): void {
    this.saved.delete(id);
    this.unreadable.delete(id);
    if (text === null) {
      return;
    }

    const saved = readSaved(text);
    const whole =
      saved !== null &&
      (this.readyTab(id) !== null || (saved.name !== undefined && saved.order !== undefined));
    if (whole) {
      this.saved.set(id, saved);
    } else {
      this.unreadable.add(id);
    }
  }

  /** Something else in this browser has saved, which is never this window. */
  private readonly onStorage = ({ key, storageArea }: StorageEvent) => {
    if (storageArea !== null && storageArea !== localStorage) {
      return;
    }

    if (key === null) {
      this.readAll();
      this.steps = [];
      if (this.beginning !== null) {
        this.beginning = { saved: new Map(), steps: [] };
      }
    } else if (key.startsWith(this.prefix)) {
      this.hear(key.slice(this.prefix.length));
    } else {
      return;
    }

    this.tell();
  };

  /** Takes over what another window has saved of a tab. */
  private readonly hear = (id: string) => {
    // As it is now. What an event brings can be older than what this window has saved since.
    const text = localStorage.getItem(this.prefix + id);
    const own = this.saved.get(id);
    if (text === (own === undefined ? null : JSON.stringify(own))) {
      return;
    }

    const before = this.state.tabs.find((tab) => tab.id === id)?.pane ?? null;
    this.read(id, text);
    const saved = this.saved.get(id);
    if (saved?.pane != null) {
      // What somebody has hold of here is still the same chart.
      this.saved.set(id, { ...saved, pane: keepCharts(saved.pane, before) });
    }
    this.unsaved.delete(id);
    // To undo or cancel from here would take back what the other window did.
    const others = (step: Step) => step.id !== id;
    this.steps = this.steps.filter(others);
    if (this.beginning !== null) {
      this.beginning.saved.delete(id);
      this.beginning.steps = this.beginning.steps.filter(others);
    }
  };

  private tell(): void {
    this.state = this.work();
    this.listeners.forEach((listener) => listener());
  }

  private work(): TabState {
    const all = [
      ...this.ready.map((ready, i): Tab => {
        const fixed = ready.fixed === true;
        const { name, order, pane }: TabChange = this.saved.get(ready.id) ?? {};
        return {
          id: ready.id,
          name: fixed ? ready.name : (name ?? ready.name),
          order: order ?? i,
          pane: fixed || pane === undefined ? ready.pane : pane,
          ready,
          changed: !fixed && (name !== undefined || pane !== undefined),
          fixed,
        };
      }),
      ...[...this.saved]
        .filter(([id]) => this.readyTab(id) === null)
        .map(([id, { name = '', order = 0, pane = null }]): Tab => ({
          id,
          name,
          order,
          pane,
          ready: null,
          changed: true,
          fixed: false,
        })),
    ].sort((a, b) => a.order - b.order || (a.id < b.id ? -1 : 1));
    this.row = all;
    const isDeleted = ({ id, fixed = false }: Pick<ReadyTab, 'id'> & { fixed?: boolean }) =>
      !fixed && this.saved.get(id)?.deleted === true;
    const tabs = all.filter((tab) => !isDeleted(tab));
    const unreadable = this.unreadable.size;

    return {
      // Two windows can each have deleted all but one.
      tabs: tabs.length > 0 ? tabs : all.slice(0, 1),
      deleted: this.ready.filter(isDeleted),
      problem:
        this.failure ??
        (unreadable > 0
          ? `${unreadable} saved ${unreadable === 1 ? 'tab' : 'tabs'} cannot be read by this version, and ${unreadable === 1 ? 'is' : 'are'} left as ${unreadable === 1 ? 'it is' : 'they are'}.`
          : null),
      canUndo: this.steps.length > 0,
    };
  }
}
