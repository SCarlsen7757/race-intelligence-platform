import type { ClassGroup } from '../settings';

declare global {
  /** The usual classes that count as one, for a page that `server.mjs` tells nothing. */
  const __CAR_CLASSES__: readonly ClassGroup[];

  /** What the page is told besides what the shared code reads. */
  interface RipConfig {
    readonly carClasses?: readonly ClassGroup[];
  }
}
