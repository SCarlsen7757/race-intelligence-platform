import {
  useEffect,
  useId,
  useLayoutEffect,
  useMemo,
  useRef,
  useState,
  type ChangeEvent,
} from 'react';
import { CopyButton } from '../ui/CopyButton';
import { download } from '../ui/download';
import { fileName, layoutText, problemsText, textForAi } from './layoutText';
import type { Size } from './catalogue';
import type { Pane } from './pane';
import { chosenParts, pick } from './parts';
import {
  MOST_TABS,
  readLayout,
  type KnownChart,
  type LayoutPlace,
  type LayoutTab,
} from './readLayout';
import type { Layout } from './useLayout';

/** Far more than any layout has. */
const LARGEST_FILE = 1_000_000;

/** The room for the charts, in the pixels that their least sizes are in. */
function measure(): Size {
  const { width, height } = (
    document.querySelector('.layout') ?? document.documentElement
  ).getBoundingClientRect();
  // Everything is larger on a large screen, and so are the least sizes.
  const zoom = Number(getComputedStyle(document.documentElement).getPropertyValue('--zoom')) || 1;
  return { width: width / zoom, height: height / zoom };
}

/** Layouts to and from somewhere else: an AI, a file or a friend. */
export function LayoutDialog({
  layout: { tab, screen, store, show },
  charts,
  onClose,
}: {
  layout: Layout;
  charts: readonly KnownChart[];
  onClose: () => void;
}) {
  const [room, setRoom] = useState(measure);
  useEffect(() => {
    const again = () => setRoom(measure());
    window.addEventListener('resize', again);
    return () => window.removeEventListener('resize', again);
  }, []);
  const place = useMemo((): LayoutPlace => ({ screen, charts, room }), [screen, charts, room]);
  const [text, setText] = useState('');
  const [failure, setFailure] = useState<string | null>(null);
  const read = useMemo(() => (text.trim() === '' ? null : readLayout(text, place)), [text, place]);

  const dialog = useRef<HTMLDialogElement>(null);
  const result = useRef<HTMLDivElement>(null);
  /** Whether what came in is from a file, whose button is below the result. */
  const isFromFile = useRef(false);
  useEffect(() => {
    if (isFromFile.current) {
      isFromFile.current = false;
      result.current!.focus();
    }
  }, [text, failure]);
  const heading = useId();
  const answer = useId();
  useLayoutEffect(() => dialog.current!.showModal(), []);

  // Also the tabs that this session does not show.
  const all = store.get().tabs.filter(({ fixed }) => !fixed);
  const inIt = all.flatMap(({ name, pane }) => (pane === null ? [] : [{ name, pane }]));
  const isLeftOut = inIt.length < all.length;
  const own = tab.pane === null || tab.fixed ? null : { name: tab.name, pane: tab.pane };
  const save = (name: string, saved: readonly LayoutTab[]) =>
    download(fileName(screen, name), 'application/json', layoutText(screen, saved));
  const openFile = async ({ target }: ChangeEvent<HTMLInputElement>) => {
    const file = target.files?.[0];
    // The same one can be chosen again, when it has been changed.
    target.value = '';
    if (file === undefined) {
      return;
    }

    if (file.size > LARGEST_FILE) {
      setFailure('This file is too large to be a layout.');
      return;
    }

    try {
      const next = await file.text();
      isFromFile.current = true;
      setText(next);
      setFailure(null);
    } catch {
      setFailure('The browser cannot read this file.');
    }
  };

  return (
    <dialog ref={dialog} className="share" aria-labelledby={heading} onClose={onClose}>
      <header>
        <h2 id={heading}>Share or import</h2>
        <button type="button" className="button" onClick={() => dialog.current!.close()}>
          Close
        </button>
      </header>
      <div className="share__body">
        <section>
          <h3>Make it with an AI</h3>
          <ol>
            <li>
              Paste this into the chat of any AI. It says what the dashboard can show, and what you
              have now.
              <CopyButton label="Copy for an AI" text={textForAi(place, own)} />
            </li>
            <li>Tell the AI what you want to see.</li>
            <li>
              <label htmlFor={answer}>Paste its whole answer here.</label>
              <textarea
                id={answer}
                rows={5}
                spellCheck={false}
                value={text}
                onChange={(event) => {
                  setText(event.target.value);
                  setFailure(null);
                }}
              />
            </li>
          </ol>
        </section>
        <div ref={result} className="share__result" tabIndex={-1}>
          <div role="status">
            {failure !== null && <p className="share__problem">{failure}</p>}
            {failure === null && read !== null && (
              <Messages problems={read.problems} notes={read.notes} count={read.tabs.length} />
            )}
          </div>
          {failure === null && read !== null && read.problems.length > 0 && (
            <CopyButton
              key={text}
              label="Copy this for the AI"
              text={problemsText([...read.problems, ...read.notes])}
            />
          )}
          {failure === null && read !== null && read.tabs.length > 0 && (
            <section>
              <div className="share__tabs">
                {read.tabs.map(({ name, pane }, i) => (
                  <figure key={i}>
                    <figcaption>{name}</figcaption>
                    <Drawing pane={pane} charts={charts} />
                  </figure>
                ))}
              </div>
              <div className="share__buttons">
                <button
                  type="button"
                  className="button"
                  onClick={() => {
                    show(store.addAll(read.tabs, tab.id)[0]!);
                    dialog.current!.close();
                  }}
                >
                  {read.tabs.length === 1 ? 'Add as a new tab' : `Add ${read.tabs.length} new tabs`}
                </button>
                {read.tabs.length === 1 && !tab.fixed && (
                  <button
                    type="button"
                    className="button"
                    onClick={() => {
                      store.change(tab.id, { pane: read.tabs[0]!.pane });
                      dialog.current!.close();
                    }}
                  >
                    Replace the charts in {tab.name}
                  </button>
                )}
              </div>
            </section>
          )}
        </div>
        <section>
          <h3>Files</h3>
          <div className="share__buttons">
            <button
              type="button"
              className="button"
              disabled={own === null}
              onClick={() => save(tab.name, [own!])}
            >
              Save this tab
            </button>
            <button
              type="button"
              className="button"
              disabled={inIt.length === 0 || inIt.length > MOST_TABS}
              onClick={() => save('all tabs', inIt)}
            >
              Save all tabs
            </button>
            <label className="button share__file">
              Open a file
              <input
                type="file"
                className="visually-hidden"
                accept=".json,application/json"
                onChange={(event) => void openFile(event)}
              />
            </label>
          </div>
          {isLeftOut && <p className="share__left-out">A tab without charts is not saved.</p>}
        </section>
      </div>
    </dialog>
  );
}

function Messages({
  problems,
  notes,
  count,
}: {
  problems: readonly string[];
  notes: readonly string[];
  /** Of the tabs that were read. */
  count: number;
}) {
  return (
    <>
      {problems.length === 0 && (
        <p className="visually-hidden">
          {count === 1 ? 'One tab is ready to be used.' : `${count} tabs are ready to be used.`}
        </p>
      )}
      {problems.length > 0 && (
        <>
          <p className="share__problem">This layout cannot be used.</p>
          <ul>
            {problems.map((problem, i) => (
              <li key={i}>{problem}</li>
            ))}
          </ul>
        </>
      )}
      {notes.length > 0 && (
        <ul className="share__notes">
          {notes.map((note, i) => (
            <li key={i}>{note}</li>
          ))}
        </ul>
      )}
    </>
  );
}

/** Where everything will be. */
function Drawing({ pane, charts }: { pane: Pane; charts: readonly KnownChart[] }) {
  if ('split' in pane) {
    const shares = pane.parts.map(({ size }) => `${Math.round(size * 100)}%`).join(', ');
    return (
      <div
        className="drawing"
        data-split={pane.split}
        role="group"
        aria-label={`${pane.split === 'row' ? 'Beside' : 'Above'} each other: ${shares}`}
      >
        {pane.parts.map((part, i) => (
          <div key={i} style={{ flexGrow: part.size }}>
            <Drawing pane={part.pane} charts={charts} />
          </div>
        ))}
      </div>
    );
  }

  const chart = charts.find(({ id }) => id === pane.chart);
  // With what the chart puts right.
  const chosen = chart === undefined ? null : chosenParts(chart, pane.show);
  return (
    <p className="drawing__chart">
      {chart?.name ?? pane.chart}
      {chosen !== null && (
        <small>
          {pick(chart!.parts ?? [], chosen)
            .map(({ name }) => name)
            .join(', ')}
        </small>
      )}
    </p>
  );
}
