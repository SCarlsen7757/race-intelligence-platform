import { useEffect, useId, useRef, useState } from 'react';
import type { ShownCharts } from './catalogue';

/** Every chart there is, to choose one from. */
export function ChartList({
  charts,
  title,
  onChoose,
  onClose,
}: {
  charts: ShownCharts;
  title: string;
  onChoose: (chart: string) => void;
  onClose: () => void;
}) {
  const dialog = useRef<HTMLDialogElement>(null);
  const heading = useId();
  const [search, setSearch] = useState('');
  useEffect(() => dialog.current!.showModal(), []);

  const words = search.toLowerCase().split(/\s+/).filter(Boolean);
  const found = [...charts.values()].filter(({ name, subject, about }) => {
    const text = `${name} ${subject} ${about}`.toLowerCase();
    return words.every((word) => text.includes(word));
  });
  const subjects = [...new Set(found.map(({ subject }) => subject))];

  return (
    <dialog
      ref={dialog}
      className="chart-list"
      aria-labelledby={heading}
      {...{ closedby: 'any' }}
      onClose={onClose}
    >
      <form
        onSubmit={(event) => {
          event.preventDefault();
          if (found[0] !== undefined) {
            onChoose(found[0].id);
          }
        }}
      >
        <h2 id={heading}>{title}</h2>
        <button type="button" className="button" onClick={() => dialog.current!.close()}>
          Close
        </button>
        <input
          type="search"
          autoFocus
          aria-label="Search the charts"
          placeholder="Search"
          value={search}
          onChange={(event) => setSearch(event.target.value)}
        />
        <p className="visually-hidden" role="status">
          {words.length === 0
            ? ''
            : found.length === 0
              ? 'No chart has these words'
              : `${found.length} ${found.length === 1 ? 'chart' : 'charts'}`}
        </p>
      </form>
      <div className="chart-list__found">
        {subjects.map((subject) => (
          <section key={subject}>
            <h3>{subject}</h3>
            {found
              .filter((chart) => chart.subject === subject)
              .map(({ id, name, about, missing }) => (
                <button key={id} type="button" onClick={() => onChoose(id)}>
                  <b>{name}</b>
                  <span>{about}</span>
                  {missing !== null && <small>Nothing to show now: {lower(missing)}</small>}
                </button>
              ))}
          </section>
        ))}
        {found.length === 0 && <p>No chart has these words.</p>}
      </div>
    </dialog>
  );
}

const lower = (text: string) => text.charAt(0).toLowerCase() + text.slice(1);
