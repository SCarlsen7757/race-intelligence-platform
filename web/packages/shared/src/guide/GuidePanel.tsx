import { memo, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { here } from '../config/here';
import { useSim } from '../sim/sim';
import { isPhone } from '../ui/textSize';
import { GuideArticle } from './GuideArticle';
import { PanelContext } from './GuideLink';
import { guidePages, START } from './pages';

export interface GuidePanelProps {
  first: string;
  side: 'left' | 'right';
  onClose: () => void;
}

/**
 * One page of the guide over the screen. What is behind it goes on, and can be used.
 *
 * Remembered, because the screen behind it is drawn again ten times a second.
 */
export const GuidePanel = memo(function GuidePanel({ first, side, onClose }: GuidePanelProps) {
  const pages = guidePages(useSim());
  const [trail, setTrail] = useState<readonly string[]>([first]);
  const id = trail.at(-1)!;
  const page = pages.find((each) => each.id === id) ?? pages.find((each) => each.id === START)!;
  const turn = useMemo(() => (next: string) => setTrail((before) => [...before, next]), []);

  const panel = useRef<HTMLDialogElement>(null);
  useLayoutEffect(() => {
    const box = panel.current!;
    const opener = document.activeElement;
    const covers = isPhone() && typeof box.showModal === 'function';
    if (covers) {
      // It covers everything there, so nothing behind it may be reached.
      box.showModal();
    } else if (typeof box.showPopover === 'function') {
      box.showPopover();
    } else {
      // A browser that does not know the attribute shows it as an ordinary dialog.
      box.open = true;
    }
    box.querySelector('h2')!.focus();

    return () => {
      if (covers) {
        // It gives the keyboard back itself. Until it is closed, nothing else can have it.
        box.close();
        return;
      }

      // The keyboard goes back, unless it has gone somewhere else in the meantime.
      if (box.contains(document.activeElement) && opener instanceof HTMLElement) {
        opener.focus();
      }
    };
  }, []);

  return (
    <dialog
      ref={panel}
      popover="manual"
      className="guide-panel"
      data-side={side}
      aria-label="Guide"
      onClose={({ currentTarget }) => {
        // The word of it comes later, and React opens it twice in development.
        if (!currentTarget.open) {
          onClose();
        }
      }}
      onKeyDown={(event) => {
        if (event.key === 'Escape') {
          event.stopPropagation();
          onClose();
        }
      }}
    >
      <div className="guide-panel__head">
        {trail.length > 1 && (
          <button
            type="button"
            className="button"
            onClick={() => setTrail((before) => before.slice(0, -1))}
          >
            Back
          </button>
        )}
        {/* Not a link of the guide: it is the one that does leave the panel. */}
        <a className="button" href={here(`guide/${page.id}`)} target="_blank" rel="noreferrer">
          Open the guide
        </a>
        <button type="button" className="button" onClick={onClose}>
          Close
        </button>
      </div>
      <div className="guide">
        <PanelContext value={turn}>
          <GuideArticle page={page} pages={pages} />
        </PanelContext>
      </div>
    </dialog>
  );
});
