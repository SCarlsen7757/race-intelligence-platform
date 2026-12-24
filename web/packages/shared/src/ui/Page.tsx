import { Link } from '@tanstack/react-router';
import type { ReactNode } from 'react';
import { useConnected } from '../live/useLive';
import { ErrorBanner } from './ErrorBanner';

interface PageProps {
  title: string;
  /** What the title alone does not say, such as the type of session. */
  details?: ReactNode;
  /** The page shows live data, so it must tell when that stops arriving. */
  live?: boolean;
  /** Why the live data on the page is old, although the connection works. Null while it is not. */
  stopped?: string | null;
  /** The way back to the list of sessions. Every page has it but the list itself. */
  back?: boolean;
  /** The section of the guide that explains the page. Every page has one but the guide itself. */
  guide?: string;
  /** Ways to the other screens about the same thing. */
  links?: ReactNode;
  /** A row under the header, such as tabs. */
  row?: ReactNode;
  /** As tall as the window, so that what is on it can share that room. */
  fill?: boolean;
  /** Drawn with the old panels and their colours. */
  legacy?: boolean;
  children: ReactNode;
}

/** The frame around every screen: what it is about, the way back, and what is wrong if anything is. */
export function Page({
  title,
  details,
  live,
  stopped = null,
  back = true,
  guide,
  links,
  row,
  fill,
  legacy,
  children,
}: PageProps) {
  return (
    <div
      className={['page', fill === true && 'page--fill', legacy === true && 'page--legacy']
        .filter(Boolean)
        .join(' ')}
    >
      <header className="page__header">
        {back && (
          <Link to="/" className="button">
            Sessions
          </Link>
        )}
        <h1 className="page__title">{title}</h1>
        {details !== undefined && <p className="page__details">{details}</p>}
        <div className="page__end">
          {live === true && <Connection stopped={stopped} />}
          {links}
          {guide !== undefined && (
            <Link to="/guide" hash={guide} className="button">
              Guide
            </Link>
          )}
        </div>
      </header>

      {row}
      <ErrorBanner />

      <main className="page__main">{children}</main>
    </div>
  );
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
