import { createContext, useContext } from 'react';

/** Opens a page of the guide over the screen. Beside what it is about, when that is given. */
export type OpenGuide = (page: string, about?: Element | null) => void;

/** Null on a screen without a guide, such as the guide itself. */
export const GuideContext = createContext<OpenGuide | null>(null);

export const useGuide = () => useContext(GuideContext);

/** In the corner of a chart, right inside it: what does it show? */
export function HelpButton({ name, page }: { name: string; page: string }) {
  const open = useGuide();

  return (
    open !== null && (
      <button
        type="button"
        className="help"
        aria-label={`Help: ${name}`}
        title="Help"
        onClick={(event) => open(page, event.currentTarget.parentElement)}
      >
        <svg viewBox="0 0 16 16" aria-hidden="true">
          <path d={HELP_ICON} />
        </svg>
      </button>
    )
  );
}

/** A question mark. */
export const HELP_ICON = 'M5 5.6a3 2.9 0 1 1 4.6 2.5C8.5 8.8 8 9.2 8 10.4M8 12.5v1.4';
