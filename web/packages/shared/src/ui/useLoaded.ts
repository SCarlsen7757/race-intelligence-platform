import { useEffect, useSyncExternalStore } from 'react';

/* A logo that every car of a class has is fetched once, and until then something else is drawn in its place. */

const loaded = new Set<string>();
const coming = new Map<string, HTMLImageElement>();
const listeners = new Set<() => void>();

function load(src: string) {
  if (loaded.has(src) || coming.has(src)) {
    return;
  }

  const picture = new Image();
  coming.set(src, picture);
  picture.fetchPriority = 'low';
  picture.onload = () => {
    coming.delete(src);
    loaded.add(src);
    listeners.forEach((listener) => listener());
  };
  // The next one who wants it tries again.
  picture.onerror = () => coming.delete(src);
  picture.src = src;
}

/** For one that was there, but could not be drawn after all. */
export function forget(src: string) {
  loaded.delete(src);
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** Whether a picture is there to be drawn. Asks for it when it is not. */
export function useLoaded(src: string | null): boolean {
  useEffect(() => {
    if (src !== null) {
      load(src);
    }
  }, [src]);

  return useSyncExternalStore(
    subscribe,
    () => src !== null && loaded.has(src),
    () => false,
  );
}
