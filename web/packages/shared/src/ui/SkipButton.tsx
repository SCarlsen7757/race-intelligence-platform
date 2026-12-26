import type { RefObject } from 'react';

/** Past the header and the tabs, for whoever goes through the page with the keyboard. */
export function SkipButton({ to }: { to: RefObject<HTMLElement | null> }) {
  return (
    <button type="button" className="button page__skip" onClick={() => to.current!.focus()}>
      Skip to the content
    </button>
  );
}
