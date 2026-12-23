import { useRef } from 'react';

interface WallToolbarProps {
  title: string;
  picking: boolean;
  isEmpty: boolean;
  onTogglePicking: () => void;
  onExport: () => void;
  onImport: (file: File) => void;
  onReset: () => void;
}

/** The wall's heading, and everything that acts on the wall as a whole. */
export function WallToolbar({
  title,
  picking,
  isEmpty,
  onTogglePicking,
  onExport,
  onImport,
  onReset,
}: WallToolbarProps) {
  const fileInputRef = useRef<HTMLInputElement>(null);

  return (
    <header className="wall__header">
      {/*
        The car is named once, here, rather than on every tile. Every widget on the wall is about
        the same driver, so repeating it twelve times would be twelve pieces of furniture saying
        something the heading already said.
      */}
      <h2 className="wall__title">{title}</h2>

      <button
        type="button"
        className="link-button"
        aria-expanded={picking}
        onClick={onTogglePicking}
      >
        {picking ? 'Cancel' : '+ Add widget'}
      </button>

      <button type="button" className="link-button" disabled={isEmpty} onClick={onExport}>
        Export
      </button>

      {/*
        The input is the file picker; the button is what anyone can see. A bare file input cannot
        be styled to match anything around it and reads as a foreign control in a dashboard, so it
        stays hidden and the button clicks it.
      */}
      <button type="button" className="link-button" onClick={() => fileInputRef.current?.click()}>
        Import
      </button>

      <button type="button" className="link-button" onClick={onReset}>
        Reset
      </button>
      <input
        ref={fileInputRef}
        type="file"
        accept="application/json,.json"
        className="wall__file-input"
        aria-label="Import a wall"
        onChange={(event) => {
          const file = event.target.files?.[0];
          // Cleared so choosing the same file twice fires again. A picker that silently does
          // nothing the second time reads as broken, and re-importing after a bad edit is exactly
          // when somebody would try it.
          event.target.value = '';
          if (file !== undefined) {
            onImport(file);
          }
        }}
      />
    </header>
  );
}
