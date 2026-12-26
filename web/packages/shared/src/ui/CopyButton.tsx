import { useEffect, useId, useRef, useState } from 'react';

const SAID_MS = 4000;

function selectAll(field: HTMLTextAreaElement) {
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
export function CopyButton({ label, text }: { label: string; text: string }) {
  const [state, setState] = useState<'copied' | 'failed' | null>(null);
  const field = useRef<HTMLTextAreaElement>(null);
  const name = useId();

  useEffect(() => {
    if (state === 'failed') {
      selectAll(field.current!);
    } else if (state === 'copied') {
      const timer = setTimeout(() => setState(null), SAID_MS);
      return () => clearTimeout(timer);
    }

    return undefined;
  }, [state]);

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
      <button type="button" className="button" onClick={() => void copy()}>
        {label}
      </button>
      <span id={name} role="status">
        {state === 'copied'
          ? 'Copied'
          : state === 'failed'
            ? 'The browser does not allow it here. The text is selected, so press Ctrl+C.'
            : ''}
      </span>
      {state === 'failed' && (
        <textarea ref={field} readOnly rows={3} aria-labelledby={name} value={text} />
      )}
    </div>
  );
}
