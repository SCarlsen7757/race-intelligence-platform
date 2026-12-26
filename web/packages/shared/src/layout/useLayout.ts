import { useNavigate, useSearch } from '@tanstack/react-router';
import { useCallback, useState, useSyncExternalStore } from 'react';
import { useSim } from '../sim/sim';
import { isPhone, textSize } from '../ui/textSize';
import type { Chart, Size } from './catalogue';
import { leastSize, type ChartPane, type Pane } from './pane';
import { chosenParts } from './parts';
import { TabStore, type ReadyTab, type Tab, type TabState } from './TabStore';

/** Up to this, a tablet on its side, charts go below each other when there is no room for them side by side. */
const SMALL = 1200;
/** For a chart that this version does not know. */
const UNKNOWN: Size = { width: 160, height: 60 };

export interface TabSearch {
  /** Which tab this window shows. */
  readonly tab?: string;
}

export const parseTabSearch = ({ tab }: Record<string, unknown>): TabSearch =>
  typeof tab === 'string' || typeof tab === 'number' ? { tab: String(tab) } : {};

/** The tabs of a screen, and which one this window shows. */
export interface Layout extends TabState {
  /** What its layouts are for, such as `raceroom/live`. */
  readonly screen: string;
  readonly tab: Tab;
  readonly store: TabStore;
  readonly editing: boolean;
  /** Begins to change the tabs, or keeps what was changed. */
  readonly edit: (editing: boolean) => void;
  /** Takes back everything since Edit was pressed, and ends it. */
  readonly cancel: () => void;
  readonly show: (id: string) => void;
  /** Changes the charts of the tab on screen. */
  readonly arrange: (change: (pane: Pane | null) => Pane | null, what?: string) => void;
}

const NONE: readonly string[] = [];

/**
 * `ready` are the tabs that come with the dashboard, always the same ones. Those that mean nothing in
 * this session are `hidden`, and stay saved for the ones where they do.
 */
export function useLayout(
  kind: 'live' | 'stored',
  ready: readonly ReadyTab[],
  hidden: readonly string[] = NONE,
): Layout {
  const { gameKey } = useSim();
  const [store] = useState(() => new TabStore(`layout:${gameKey}:${kind}:`, ready));
  const state = useSyncExternalStore(store.subscribe, store.get);
  const isShown = ({ id }: { readonly id: string }) => !hidden.includes(id);
  const all = state.tabs.filter(isShown);
  const [editing, setEditing] = useState(false);
  /** The tab that Edit was pressed on. */
  const [began, setBegan] = useState<string>();
  const wanted = useSearch({ strict: false, select: (search) => (search as TabSearch).tab });
  const navigate = useNavigate();
  const show = useCallback(
    (id: string) =>
      void navigate({
        to: '.',
        search: (search: TabSearch) => ({ ...search, tab: id }),
        replace: true,
        resetScroll: false,
      }),
    [navigate],
  );

  // Without a tab in the address it stays on the one it began with, also when that is moved.
  const [first] = useState(() => all[0]!.id);
  const withId = (id: string | undefined) => all.find((tab) => tab.id === id);
  // An address from somebody else can be about a tab that is only in their browser.
  const tab = withId(wanted) ?? withId(first) ?? all[0]!;

  return {
    ...state,
    tabs: all,
    deleted: state.deleted.filter(isShown),
    screen: `${gameKey}/${kind}`,
    tab,
    store,
    editing,
    edit(on) {
      if (on === editing) {
        return;
      }

      if (on) {
        store.begin();
        setBegan(tab.id);
      } else {
        store.finish();
      }
      setEditing(on);
    },
    cancel() {
      store.cancel();
      setEditing(false);
      // The one in the address may have been made since.
      const tabs = store.get().tabs.filter(isShown);
      const has = (id: string | undefined) => tabs.some((it) => it.id === id);
      if (wanted !== undefined && !has(wanted)) {
        show(has(began) ? began! : tabs[0]!.id);
      }
    },
    show,
    arrange(change, what) {
      // As it is now. Another window can have changed it since this one was drawn.
      const now = store.get().tabs.find(({ id }) => id === tab.id);
      const pane = now === undefined ? null : change(now.pane);
      if (now !== undefined && pane !== now.pane) {
        store.change(tab.id, { pane }, what);
      }
    },
  };
}

const onResize = (listener: () => void) => {
  window.addEventListener('resize', listener);
  return () => window.removeEventListener('resize', listener);
};

export const leastOf =
  (charts: ReadonlyMap<string, Pick<Chart<never>, 'least' | 'leastWith' | 'parts'>>) =>
  ({ chart: id, show }: ChartPane): Size => {
    const chart = charts.get(id);
    if (chart === undefined) {
      return UNKNOWN;
    }

    const chosen = chosenParts(chart, show);
    return (chosen === null ? undefined : chart.leastWith?.(chosen)) ?? chart.least;
  };

/** Whether the charts of the tab go below each other, because the window is too narrow for panes. */
export function useStacked({ tab, editing }: Layout, least: (pane: ChartPane) => Size): boolean {
  const phone = useSyncExternalStore(onResize, isPhone);
  // In the pixels of the charts. Larger text leaves less room.
  const width = useSyncExternalStore(onResize, () => window.innerWidth / textSize());
  if (phone) {
    return true;
  }

  // Not while it is being arranged, which would take the panes away from under the mouse.
  return !editing && width < SMALL && tab.pane !== null && leastSize(tab.pane, least).width > width;
}
