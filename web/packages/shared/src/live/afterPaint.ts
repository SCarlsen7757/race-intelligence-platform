/** The longest that messages can keep the next drawing back, for a device that can't even read them in time. */
export const MOST_READING_MS = 500;

/**
 * Calls back once what is drawn now is on the screen, and the messages that came in the meantime have been read.
 *
 * A hidden tab has no frames. There it calls back when the tab is shown, before anything of it is seen.
 *
 * @param read How many messages have been read.
 */
export function afterPaint(read: () => number, done: () => void): void {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const end = () => {
    cancelAnimationFrame(frame);
    clearTimeout(timer);
    document.removeEventListener('visibilitychange', end);
    done();
  };

  // The browser hands over waiting messages one by one, with other work in between. There are no more when none has
  // come between two timers.
  const frame = requestAnimationFrame(() => {
    const until = performance.now() + MOST_READING_MS;
    let before = -1;
    const look = () => {
      const now = read();
      if (now === before || performance.now() >= until) {
        end();
      } else {
        before = now;
        timer = setTimeout(look);
      }
    };
    timer = setTimeout(look);
  });
  document.addEventListener('visibilitychange', end);
}
