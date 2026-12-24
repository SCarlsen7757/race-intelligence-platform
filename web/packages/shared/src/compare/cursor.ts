import { useSyncExternalStore } from 'react';

/** The place on the lap that is being pointed at. Only those who show it are drawn again when it moves. */
export class Cursor {
  private place: number | null = null;
  private readonly listeners = new Set<() => void>();

  readonly current = (): number | null => this.place;

  readonly subscribe = (listener: () => void): (() => void) => {
    this.listeners.add(listener);
    return () => this.listeners.delete(listener);
  };

  readonly set = (place: number | null): void => {
    if (place !== this.place) {
      this.place = place;
      this.listeners.forEach((listener) => listener());
    }
  };
}

export const useCursor = (cursor: Cursor): number | null =>
  useSyncExternalStore(cursor.subscribe, cursor.current, cursor.current);
