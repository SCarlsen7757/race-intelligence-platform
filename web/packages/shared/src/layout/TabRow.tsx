import { Link } from '@tanstack/react-router';
import { useEffect, useRef, useState, type ReactNode } from 'react';
import { MaybeButton } from '../ui/MaybeButton';
import { LONGEST_NAME } from './TabStore';
import type { TabSearch, Layout } from './useLayout';

/** The tabs of a screen, and in Edit what can be done with the one that is shown. */
export function TabRow({
  layout,
  canEdit,
  children,
}: {
  layout: Layout;
  canEdit: boolean;
  /** What applies to all of the tabs. */
  children?: ReactNode;
}) {
  const { tabs, tab, deleted, problem, store, show, edit } = layout;
  const editing = canEdit && layout.editing;
  const at = tabs.indexOf(tab);
  const add = () => {
    edit(true);
    show(store.add('New tab', null, tab.id));
  };
  const remove = () => {
    show((tabs[at + 1] ?? tabs[at - 1])!.id);
    store.delete(tab.id);
    ofTab.current!.focus();
  };
  /** What can be done with the tab, for the focus when the button that was pressed is gone. */
  const ofTab = useRef<HTMLDivElement>(null);

  return (
    <div className="tabs">
      {(canEdit || tabs.length > 1) && (
        <nav aria-label="Tabs">
          {tabs.map(({ id, name }) =>
            id === tab.id && editing && !tab.fixed ? (
              <Rename key={id} name={name} onRename={(next) => store.change(id, { name: next })} />
            ) : (
              <Current key={id} current={id === tab.id}>
                <Link
                  to="."
                  search={(search: TabSearch) => ({ ...search, tab: id })}
                  replace
                  resetScroll={false}
                  aria-current={id === tab.id ? 'page' : undefined}
                >
                  {name}
                </Link>
              </Current>
            ),
          )}
        </nav>
      )}
      {canEdit && (
        <button
          type="button"
          className="tabs__add"
          aria-label="Add a tab"
          title="Add a tab"
          onClick={add}
        >
          +
        </button>
      )}
      {editing && (
        <div
          ref={ofTab}
          tabIndex={-1}
          className="tabs__edit"
          role="group"
          aria-label={`The tab ${tab.name}`}
        >
          <MaybeButton isPossible={at > 0} onClick={() => store.shift(tab.id, -1, tabs)}>
            Move left
          </MaybeButton>
          <MaybeButton
            isPossible={at < tabs.length - 1}
            onClick={() => store.shift(tab.id, 1, tabs)}
          >
            Move right
          </MaybeButton>
          {tab.fixed ? (
            <span>This tab can only be moved</span>
          ) : (
            <>
              <button
                type="button"
                onClick={() =>
                  show(store.add(`${tab.name} copy`.slice(0, LONGEST_NAME), tab.pane, tab.id))
                }
              >
                Copy
              </button>
              <MaybeButton isPossible={tabs.length > 1} onClick={remove}>
                Delete
              </MaybeButton>
            </>
          )}
          {tab.ready !== null && tab.changed && (
            <button
              type="button"
              onClick={() => {
                store.reset(tab.id);
                ofTab.current!.focus();
              }}
            >
              Back to the original
            </button>
          )}
          {deleted.map(({ id, name }) => (
            <button
              key={id}
              type="button"
              onClick={() => {
                store.restore(id);
                show(id);
                ofTab.current!.focus();
              }}
            >
              Bring back {name}
            </button>
          ))}
        </div>
      )}
      <p className="tabs__problem" role="status">
        {problem}
      </p>
      {children}
    </div>
  );
}

/** Keeps the tab on screen in view when the row is too long for the window. */
function Current({ current, children }: { current: boolean; children: React.ReactNode }) {
  const element = useRef<HTMLSpanElement>(null);
  useEffect(() => {
    if (current) {
      element.current?.scrollIntoView?.({ block: 'nearest', inline: 'nearest' });
    }
  }, [current]);

  return <span ref={element}>{children}</span>;
}

function Rename({ name, onRename }: { name: string; onRename: (name: string) => void }) {
  const [typed, setTyped] = useState<string | null>(null);
  const done = () => {
    const next = typed?.trim() ?? '';
    if (next !== '' && next !== name) {
      onRename(next);
    }
    setTyped(null);
  };

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault();
        done();
      }}
    >
      <input
        aria-label="Name of the tab"
        maxLength={LONGEST_NAME}
        size={Math.max(6, (typed ?? name).length)}
        value={typed ?? name}
        onChange={(event) => setTyped(event.target.value)}
        onBlur={done}
      />
    </form>
  );
}
