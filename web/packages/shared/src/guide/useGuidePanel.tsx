import { useCallback, useContext, useRef, useState, type ComponentType } from 'react';
import { here } from '../config/here';
import { SimBaseContext } from '../sim/sim';
import type { OpenGuide } from './GuideContext';
import type { GuidePanelProps } from './GuidePanel';

/** What of the guide is open. */
interface Help {
  readonly Panel: ComponentType<GuidePanelProps>;
  readonly page: string;
  /** Away from what it is about, so that both can be seen. */
  readonly side: 'left' | 'right';
  /** How many times one was asked for, because each begins anew. */
  readonly turn: number;
}

/**
 * The guide beside a page. It is a file of its own that is only asked for when somebody wants it. When it does not
 * come, the page goes on without it.
 */
export function useGuidePanel() {
  const sim = useContext(SimBaseContext);
  const [help, setHelp] = useState<Help | null>(null);
  const [missing, setMissing] = useState<string | null>(null);
  const turns = useRef(0);

  const open = useCallback<OpenGuide>(
    (page, about) => {
      const box = about?.getBoundingClientRect();
      const isRight = box !== undefined && box.left + box.width / 2 > window.innerWidth / 2;
      const turn = ++turns.current;
      const from = document.activeElement;
      setMissing(null);
      sim!.loadGuidePanel().then(
        (Panel) => {
          // It takes the focus, so not from somebody who has gone on meanwhile.
          const now = document.activeElement;
          if (turn === turns.current && (now === from || now === document.body)) {
            setHelp({ Panel, page, side: isRight ? 'left' : 'right', turn });
          }
        },
        () => {
          if (turn === turns.current) {
            setMissing(page);
          }
        },
      );
    },
    [sim],
  );
  const close = useCallback(() => setHelp(null), []);

  return {
    open,
    /** For when it looks as if somebody is about to open it. */
    prepare: () => void sim!.loadGuidePanel().catch(() => {}),
    panel: help !== null && (
      <help.Panel key={help.turn} first={help.page} side={help.side} onClose={close} />
    ),
    problem: (
      <div role="status">
        {missing !== null && (
          <p className="page__notice">
            <span>
              The guide could not be loaded here.{' '}
              <a href={here(`guide/${missing}`)} target="_blank" rel="noreferrer">
                Open it in a new tab
              </a>
            </span>
          </p>
        )}
      </div>
    ),
  };
}
