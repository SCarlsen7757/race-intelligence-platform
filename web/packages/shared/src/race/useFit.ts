import { useEffect, useRef } from 'react';

/** Smaller steps than this cannot be seen. */
const STEP = 0.1;
const SMALLEST = 0.2;

/** Makes the text in an element smaller for as long as there is not room for all of it. */
export function useFit<T extends HTMLElement>() {
  const element = useRef<T>(null);

  useEffect(() => {
    const box = element.current!;
    const fit = () => {
      let size = 1;
      do {
        box.style.setProperty('--fit', String(size));
        size -= STEP;
      } while (
        size >= SMALLEST &&
        (box.scrollHeight > box.clientHeight || box.scrollWidth > box.clientWidth)
      );
    };

    const resized = new ResizeObserver(fit);
    // The room, and not the text itself, which changes size here.
    resized.observe(box.parentElement!);
    const changed = new MutationObserver(fit);
    changed.observe(box, { childList: true, characterData: true, subtree: true });
    void document.fonts?.ready.then(fit);

    return () => {
      resized.disconnect();
      changed.disconnect();
    };
  }, []);

  return element;
}
