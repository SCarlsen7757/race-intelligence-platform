import { useEffect, useState, type RefObject } from 'react';

const STOP =
  ':is(a[href], button, input, select, textarea, summary, [tabindex]):not([tabindex="-1"], :disabled)';

/** Whether more is in the box than it shows, and nothing in it that the keyboard could go to instead. */
export function useScrollStop(box: RefObject<HTMLElement | null>): boolean {
  const [isStop, setIsStop] = useState(false);
  useEffect(() => {
    const element = box.current!;
    const resized = new ResizeObserver(() =>
      setIsStop(
        (element.scrollHeight > element.clientHeight + 1 ||
          element.scrollWidth > element.clientWidth + 1) &&
          element.querySelector(STOP) === null,
      ),
    );
    const watch = () => {
      resized.disconnect();
      [element, ...element.children].forEach((each) => resized.observe(each));
    };
    watch();
    // A chart shows something else once its data is there.
    const changed = new MutationObserver(watch);
    changed.observe(element, { childList: true });

    return () => {
      resized.disconnect();
      changed.disconnect();
    };
  }, [box]);

  return isStop;
}
