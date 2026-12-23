import { useSyncExternalStore } from 'react';

export type Theme = 'light' | 'dark';

const KEY = 'theme';
const listeners = new Set<() => void>();

/**
 * Runs in the document's head, before anything is drawn, so that a chosen theme never flashes the
 * other one first. Storage can be blocked, and then the page follows the system.
 */
export const THEME_SCRIPT = `try{document.documentElement.dataset.theme=localStorage.getItem('${KEY}')??''}catch{}`;

/** For an app whose security policy refuses a script inside the document. */
export function applyStoredTheme(): void {
  document.documentElement.dataset.theme = stored() ?? '';
}

function stored(): string | null {
  try {
    return localStorage.getItem(KEY);
  } catch {
    return null;
  }
}

const systemIsDark = (): MediaQueryList | undefined =>
  // Missing in the test environment.
  (window.matchMedia as typeof window.matchMedia | undefined)?.('(prefers-color-scheme: dark)');

const system = (): Theme => (systemIsDark()?.matches === true ? 'dark' : 'light');

function current(): Theme {
  const chosen = document.documentElement.dataset.theme;
  return chosen === 'light' || chosen === 'dark' ? chosen : system();
}

/**
 * Choosing what the system already uses clears the choice instead of storing it, so that the page
 * follows the system again.
 */
export function setTheme(theme: Theme): void {
  const choice = theme === system() ? null : theme;
  document.documentElement.dataset.theme = choice ?? '';
  try {
    if (choice === null) {
      localStorage.removeItem(KEY);
    } else {
      localStorage.setItem(KEY, choice);
    }
  } catch {
    // The choice still holds until the page is closed.
  }

  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  const fromAnotherTab = (event: StorageEvent) => {
    if (event.key === KEY) {
      applyStoredTheme();
      listener();
    }
  };
  const media = systemIsDark();

  listeners.add(listener);
  window.addEventListener('storage', fromAnotherTab);
  media?.addEventListener('change', listener);

  return () => {
    listeners.delete(listener);
    window.removeEventListener('storage', fromAnotherTab);
    media?.removeEventListener('change', listener);
  };
}

/** The theme on screen, whether chosen or the system's. */
export const useTheme = (): Theme => useSyncExternalStore(subscribe, current, () => 'light');
