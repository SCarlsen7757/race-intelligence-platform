import { useNavigate, useParams, type AnyRouter } from '@tanstack/react-router';
import { useId, useState } from 'react';
import { useSim } from '../sim/sim';
import { Page } from '../ui/Page';
import { GuideArticle } from './GuideArticle';
import { GuideLink } from './GuideLink';
import type { GuidePage } from './page';
import { guidePages, START } from './pages';
import { searchPages } from './search';

/** What everything on the other screens means, so that they only have to show the data. */
export function GuideView() {
  const pages = guidePages(useSim());
  const { page: wanted = START } = useParams<AnyRouter, undefined, false>({ strict: false }) as {
    page?: string;
  };
  const page = pages.find(({ id }) => id === wanted);
  const missing: GuidePage = {
    id: wanted,
    title: 'There is no such page',
    group: '',
    about: 'Search for it, or go on from here.',
    sections: [],
    see: [START],
  };

  return (
    <Page title="Guide" tab={`${(page ?? missing).title}, Guide`}>
      <div className="guide guide--whole">
        <a className="guide__jump" href="#pages">
          All pages
        </a>
        <GuideArticle page={page ?? missing} pages={pages} />
        <Contents current={page?.id} />
      </div>
    </Page>
  );
}

/** Every page, or those with some words in them. */
function Contents({ current }: { current: string | undefined }) {
  const pages = guidePages(useSim());
  const [text, setText] = useState('');
  const navigate = useNavigate();
  const status = useId();
  const found = searchPages(pages, text);
  const groups = [...new Set(pages.map(({ group }) => group))];
  const isHere = (id: string) => (id === current ? 'page' : undefined);

  return (
    <nav id="pages" className="guide__contents" aria-label="Pages">
      <search>
        <form
          onSubmit={(event) => {
            event.preventDefault();
            if (found[0] !== undefined) {
              void navigate({
                to: '/guide/{-$page}',
                params: { page: found[0].page.id },
              } as never);
            }
          }}
        >
          <input
            type="search"
            aria-label="Search the guide"
            aria-describedby={status}
            placeholder="Search"
            value={text}
            onChange={(event) => setText(event.target.value)}
          />
          <p id={status} role="status">
            {text.trim() === ''
              ? ''
              : found.length === 0
                ? 'No page has these words'
                : `${found.length} ${found.length === 1 ? 'page' : 'pages'}`}
          </p>
        </form>
      </search>
      {text.trim() !== '' ? (
        <ul>
          {found.map(({ page: { id, title, group }, term }) => (
            <li key={id}>
              <GuideLink page={id} aria-current={isHere(id)}>
                {title}
                <small>{term === null ? group : `${group}: ${term.name}`}</small>
              </GuideLink>
            </li>
          ))}
        </ul>
      ) : (
        groups.map((group) => {
          const own = pages.filter((page) => page.group === group);
          return (
            <details key={group} open={own.some(({ id }) => id === current)}>
              <summary>{group}</summary>
              <ul>
                {own.map(({ id, title }) => (
                  <li key={id}>
                    <GuideLink page={id} aria-current={isHere(id)}>
                      {title}
                    </GuideLink>
                  </li>
                ))}
              </ul>
            </details>
          );
        })
      )}
    </nav>
  );
}
