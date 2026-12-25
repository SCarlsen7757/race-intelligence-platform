import type { Layout } from './useLayout';

/** For the header of a screen with tabs. */
export function EditButtons({
  layout: { editing, edit, cancel, canUndo, store, show },
}: {
  layout: Layout;
}) {
  return (
    <>
      {editing && (
        <>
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
