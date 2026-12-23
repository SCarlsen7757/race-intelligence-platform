import { useCallback, useEffect, useRef, useState } from 'react';
import type { SimDefinition } from '../sim/sim';
import { defaultWallFor } from './catalogue';
import { fitWidget } from './geometry';
import {
  loadWallView,
  saveWallView,
  WALL_VIEW_VERSION,
  type WallView,
  type WallWidget,
} from './wallView';

/**
 * How long the wall waits before writing itself to storage.
 *
 * Long enough that a drag — which produces a layout callback per frame — writes once when it stops
 * rather than forty times while it is happening, and short enough that nobody notices.
 */
const SAVE_DELAY_MS = 400;

/** The wall this simulator was left with, saved again as it changes. */
export function useSavedWall(sim: SimDefinition, capabilities: readonly string[]) {
  const { gameKey } = sim;

  // A wall nobody has arranged gets the simulator's suggested one; a wall somebody has emptied
  // stays empty. `loadWallView` returns null only for the first, which is the whole reason it
  // distinguishes them — see the remark there.
  //
  // Fitted on the way in, not only on the way out of a file picker. Storage is as capable of
  // holding a placement outside the grid as a file is — a wall arranged in a build with different
  // widgets, or a profile someone has edited — and a tile the user cannot reach is a tile they
  // cannot remove.
  const startingWidgets = useCallback(
    () =>
      (loadWallView(gameKey)?.widgets ?? defaultWallFor(sim, capabilities)).map((widget) =>
        fitWidget(widget, sim),
      ),
    [gameKey, sim, capabilities],
  );

  const [widgets, setWidgets] = useState<WallWidget[]>(startingWidgets);

  /*
   * Saved on a trailing delay, not on every layout callback.
   *
   * The grid fires `onLayoutChange` continuously through a drag, and `localStorage` is synchronous:
   * writing each time would block the thread every chart paints on.
   *
   * A delay rather than a drag-stop event, because it covers every path that changes the wall — add,
   * remove, channel toggle, import, reset — instead of the two gestures. The effect below writes
   * whatever is still waiting when the wall goes away.
   */
  const unsaved = useRef<WallView | null>(null);

  useEffect(() => {
    unsaved.current = { version: WALL_VIEW_VERSION, widgets };

    const timer = setTimeout(() => {
      if (unsaved.current !== null) {
        saveWallView(gameKey, unsaved.current);
        unsaved.current = null;
      }
    }, SAVE_DELAY_MS);

    return () => {
      clearTimeout(timer);
    };
  }, [gameKey, widgets]);

  // On unmount, so leaving the session inside the delay never costs an arrangement.
  useEffect(
    () => () => {
      if (unsaved.current !== null) {
        saveWallView(gameKey, unsaved.current);
        unsaved.current = null;
      }
    },
    [gameKey],
  );

  return [widgets, setWidgets] as const;
}
