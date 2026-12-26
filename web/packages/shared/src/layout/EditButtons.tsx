import { useState } from 'react';
import { LayoutDialog } from './LayoutDialog';
import type { KnownChart } from './readLayout';
import type { Layout } from './useLayout';

/** For the header of a screen with tabs. */
export function EditButtons({
  layout,
  charts,
}: {
  layout: Layout;
  /** All that the screen has. */
  charts: readonly KnownChart[];
}) {
  const { editing, edit, cancel, canUndo, store, show } = layout;
  const [isSharing, setIsSharing] = useState(false);

  return (
    <>
      {editing && (
        <>
          <button type="button" className="button" onClick={() => setIsSharing(true)}>
            Share or import
          </button>
          {isSharing && (
            <LayoutDialog layout={layout} charts={charts} onClose={() => setIsSharing(false)} />
          )}
          <button
            type="button"
            className="button"
            disabled={!canUndo}
            onClick={() => {
              const id = store.undo();
              if (id !== null) {
                show(id);
              }
            }}
          >
            Undo
          </button>
          <button type="button" className="button" onClick={cancel}>
            Cancel
          </button>
        </>
      )}
      <button type="button" className="button" onClick={() => edit(!editing)}>
        {editing ? 'Done' : 'Edit'}
      </button>
    </>
  );
}
