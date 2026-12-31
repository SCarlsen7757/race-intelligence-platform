/** Messages that have waited for less than this are new enough. */
const SHORT_MS = 50;

/** The longest to go on reading before the next drawing, for a device that can't read messages as fast as they come. */
export const MOST_READING_MS = 1000;

/**
 * Calls back once what is drawn now is on the screen, and the messages that came in the meantime have been read.
 *
 * Whether a timer or a message that waits goes first is up to the browser. In one that lets the timer go first, this calls
 * back before all is read, and a slow device can still fall behind.
 *
 * A hidden tab has no frames. There it calls back when the tab is shown, before anything of it is seen.
 */
export function afterPaint(done: () => void): void {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const end = () => {
    cancelAnimationFrame(frame);
    clearTimeout(timer);
    document.removeEventListener('visibilitychange', end);
    done();
  };

  const frame = requestAnimationFrame(() => {
    const until = performance.now() + MOST_READING_MS;
    // A timer gets its turn after what waited when it was set. What waits then has come since.
    const readOn = () => {
      const from = performance.now();
      timer = setTimeout(() => {
        const now = performance.now();
        if (now - from < SHORT_MS || now >= until) {
          end();
        } else {
          readOn();
        }
      });
    };
    readOn();
  });
  document.addEventListener('visibilitychange', end);
}
