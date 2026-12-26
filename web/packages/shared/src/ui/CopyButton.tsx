import { useEffect, useId, useRef, useState, type RefObject } from 'react';
import { MaybeButton } from './MaybeButton';

const SAID_MS = 4000;

type TextField = HTMLInputElement | HTMLTextAreaElement;

function selectAll(field: TextField) {
  // Selecting alone does not bring the keyboard there in every browser.
  field.focus();
  field.select();
}

/**
 * Copies a text, and says whether that worked.
 *
 * Browsers only allow it over HTTPS and on the computer itself, and a dashboard at home is often
 * neither. Then the text is shown and selected, to be copied by hand.
 */
export function CopyButton({
  label,
  text,
  field: shown,
  isPossible = true,
  autoFocus = false,
}: {
  label: string;
  text: string;
  /** Where the text can be seen already. */
  field?: RefObject<TextField | null>;
  /** False for as long as there is no text yet. */
  isPossible?: boolean;
  autoFocus?: boolean;
}) {
  const [state, setState] = useState<'copied' | 'failed' | null>(null);
  const own = useRef<HTMLTextAreaElement>(null);
  const field = shown ?? own;
  const name = useId();

  useEffect(() => {
    if (state === 'failed') {
      selectAll(field.current!);
    } else if (state === 'copied') {
      const timer = setTimeout(() => setState(null), SAID_MS);
      return () => clearTimeout(timer);
    }

    return undefined;
  }, [state, field]);

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(text);
      setState('copied');
    } catch {
      setState('failed');
      // It is there already when this was not the first try.
      if (field.current !== null) {
        selectAll(field.current);
      }
    }
  };

  return (
    <div className="copy">
      <MaybeButton
        className="button"
        isPossible={isPossible}
        autoFocus={autoFocus}
        onClick={() => void copy()}
      >
        {label}
      </MaybeButton>
      <span id={name} role="status">
        {state === 'copied'
          ? 'Copied'
          : state === 'failed'
            ? 'The browser does not allow it here. The text is selected, so press Ctrl+C.'
            : ''}
      </span>
      {state === 'failed' && shown === undefined && (
        <textarea ref={own} readOnly rows={3} aria-labelledby={name} value={text} />
      )}
    </div>
  );
}
