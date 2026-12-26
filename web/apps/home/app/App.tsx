import { TryAgain } from '@race-intelligence/shared/ui/TryAgain.tsx';
import { useEffect, useState } from 'react';

interface Sim {
  readonly key: string;
  readonly name: string;
}

async function loadSims(): Promise<Sim[] | 'failed'> {
  try {
    const response = await fetch('/sims');
    return response.ok ? ((await response.json()) as Sim[]) : 'failed';
  } catch {
    return 'failed';
  }
}

/** The simulators of this server, each with a dashboard below its key. */
export function App() {
  const [sims, setSims] = useState<Sim[] | 'loading' | 'failed'>('loading');
  const load = () => {
    setSims('loading');
    void loadSims().then(setSims);
  };

  useEffect(() => void loadSims().then(setSims), []);

  return (
    <div className="page">
      <title>Race Intelligence</title>
      <header className="page__header">
        <h1 className="page__title">Race Intelligence</h1>
      </header>
      <main className="page__main" tabIndex={-1}>
        <p className="sims__message" role="status">
          {sims === 'failed' && 'The list of simulators could not be loaded.'}
          {sims.length === 0 && 'This server has no simulators.'}
        </p>
        {sims === 'loading' && <p className="sims__message">Loading…</p>}
        {sims === 'failed' && <TryAgain retry={load} />}
        {typeof sims !== 'string' && sims.length > 0 && (
          <ul className="sims">
            {sims.map(({ key, name }) => (
              <li key={key}>
                <a className="button" href={`/${key}/`}>
                  {name}
                </a>
              </li>
            ))}
          </ul>
        )}
      </main>
    </div>
  );
}
