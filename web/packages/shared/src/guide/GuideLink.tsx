import { Link } from '@tanstack/react-router';
import { createContext, useContext, type ReactNode } from 'react';

/** Where a link in the guide leads when it is open over a screen: to another page in the same panel. */
export const PanelContext = createContext<((page: string) => void) | null>(null);

/** The only kind of link between pages, so that none of them can take somebody away from a race. */
export function GuideLink({
  page,
  children,
  ...others
}: {
  page: string;
  children: ReactNode;
  className?: string;
  'aria-current'?: 'page' | undefined;
}) {
  const turn = useContext(PanelContext);

  return (
    <Link
      {...others}
      to="/guide/{-$page}"
      params={{ page }}
      // Whatever a key with the click means in this browser, the race stays where it is.
      {...(turn !== null && { target: '_blank' })}
      onClick={(event) => {
        // With Ctrl and the like it is still a link, to open in a new tab.
        if (turn !== null && !event.ctrlKey && !event.metaKey && !event.shiftKey && !event.altKey) {
          event.preventDefault();
          turn(page);
        }
      }}
    >
      {children}
    </Link>
  );
}
