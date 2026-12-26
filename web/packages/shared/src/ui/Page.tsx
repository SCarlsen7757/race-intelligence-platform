import { Link, useLocation } from '@tanstack/react-router';
import { useEffect, useRef, type ReactNode } from 'react';
import { GuideContext } from '../guide/GuideContext';
import { useGuidePanel } from '../guide/useGuidePanel';
import { useConnected } from '../live/useLive';
import { useSimBase } from '../sim/sim';
import { ErrorBanner } from './ErrorBanner';
import { Picture } from './Picture';
import { SkipButton } from './SkipButton';

interface PageProps {
  title: string;
  /** For the tab of the browser and its history, when the title alone could be several pages. */
  tab?: string;
  /** The game's own id of the layout that the title names, for a picture of it. */
  layoutId?: string | null | undefined;
  /** What the title alone does not say, such as the type of session. */
  details?: ReactNode;
  /** A picture of the car it is about. Only there when the header has room left. */
  car?: { readonly src: string | null; readonly alt: string };
  /** The page shows live data, so it must tell when that stops arriving. */
  live?: boolean;
  /** Why the live data on the page is old, although the connection works. Null while it is not. */
  stopped?: string | null;
  /** The way back to the list of sessions. Every page has it but the list itself. */
  back?: boolean;
  /** The page of the guide that explains this screen. Every screen has one but the guide itself. */
  guide?: string;
  /** Ways to the other screens about the same thing. */
  links?: ReactNode;
  /** A row under the header, such as tabs. */
  row?: ReactNode;
  /** As tall as the window, so that what is on it can share that room. */
  fill?: boolean;
  children: ReactNode;
}

/** The frame around every screen: what it is about, the way back, and what is wrong if anything is. */
export function Page({
  title,
  tab = title,
  layoutId,
  details,
  car,
  live,
  stopped = null,
  back = true,
  guide,
  links,
  row,
  fill,
  children,
}: PageProps) {
  const help = useGuidePanel();
  const heading = useFocusOnArrival();
  const main = useRef<HTMLElement>(null);

  return (
    <div className={fill === true ? 'page page--fill' : 'page'}>
      <title>{`${tab} | Race Intelligence`}</title>
      <header>
        <div className="page__header">
          {back && (
            <Link to="/" className="button">
              Sessions
            </Link>
          )}
          <div className="page__name">
            <h1 ref={heading} className="page__title" tabIndex={-1}>
              {title}
            </h1>
            {layoutId != null && <LayoutPicture id={layoutId} />}
          </div>
          <SkipButton to={main} />
          {details !== undefined && <p className="page__details">{details}</p>}
          {car !== undefined && (
            <div className="page__car">
              <Picture src={car.src} alt={car.alt} />
            </div>
          )}
          <div className="page__end">
            {live === true && <Connection stopped={stopped} />}
            {links}
            {guide !== undefined && (
              <button
                type="button"
                className="button"
                onPointerEnter={help.prepare}
                onFocus={help.prepare}
                onClick={() => help.open(guide)}
              >
                Guide
              </button>
            )}
          </div>
        </div>
        {row}
        {guide !== undefined && help.problem}
      </header>
      {live === true && <ErrorBanner onDismiss={() => heading.current!.focus()} />}

      <main ref={main} className="page__main" tabIndex={-1}>
        <GuideContext value={guide === undefined ? null : help.open}>{children}</GuideContext>
      </main>
      {help.panel}
    </div>
  );
}

function LayoutPicture({ id }: { id: string }) {
  const layout = useSimBase().pictures.layout(id);

  return (
    <div className="page__layout">
      <Picture src={layout?.small ?? null} large={layout?.large ?? null} />
    </div>
  );
}

/** Where the first page was. Until somebody goes on from there, the browser takes care of the focus. */
let first: string | null = null;
let hasMoved = false;

/** For a page that takes the place of the first one, at the same address. */
export const takeFocusNext = (): void => {
  hasMoved = true;
};

/**
 * The link that led here is gone, and the focus with it. Without this, the keyboard would begin at the top of
 * the document again, and nobody would hear that there is another page. An address that is corrected to the
 * one that the session has now counts as another page too.
 */
function useFocusOnArrival() {
  const heading = useRef<HTMLHeadingElement>(null);
  const path = useLocation({ select: ({ pathname }) => pathname });
  useEffect(() => {
    first ??= path;
    hasMoved ||= path !== first;
    if (hasMoved && document.activeElement === document.body) {
      heading.current!.focus({ preventScroll: true });
    }
  }, [path]);

  return heading;
}

/**
 * Numbers that have stopped look like numbers nobody is improving, so a lost connection is said out
 * loud. A working one needs no mark.
 */
function Connection({ stopped }: { stopped: string | null }) {
  const connected = useConnected();
  const problem = connected ? stopped : 'Connecting to live data…';

  return (
    <div role="status">{problem !== null && <p className="page__connection">{problem}</p>}</div>
  );
}
