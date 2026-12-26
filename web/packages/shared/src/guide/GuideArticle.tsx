import { useEffect, useRef } from 'react';
import { GuideLink } from './GuideLink';
import type { GuidePage, GuideTerm } from './page';

/** One page. Those it leads to have to be among `pages`. */
export function GuideArticle({
  page: { id, title, about, sections, see = [] },
  pages,
}: {
  page: GuidePage;
  pages: readonly GuidePage[];
}) {
  const heading = useRef<HTMLHeadingElement>(null);
  const read = useRef(id);
  useEffect(() => {
    if (read.current !== id) {
      // Whoever follows a link with the keyboard goes on from the top of the next page.
      read.current = id;
      heading.current!.focus();
    }
  }, [id]);

  return (
    <article className="guide__page">
      <h2 ref={heading} tabIndex={-1}>
        {title}
      </h2>
      <p className="guide__about">{about}</p>
      {sections.map(({ heading: name, text, terms = [], Picture }, i) => (
        <section key={i}>
          {name !== undefined && <h3>{name}</h3>}
          {text !== undefined && <p>{text}</p>}
          {Picture !== undefined && <Picture />}
          {terms.length > 0 && (
            <dl>
              {terms.map((term) => (
                <Term key={term.name} {...term} />
              ))}
            </dl>
          )}
        </section>
      ))}
      {see.length > 0 && (
        <nav className="guide__see" aria-label="See also">
          <h3>See also</h3>
          <ul>
            {pages
              .filter((page) => see.includes(page.id))
              .sort((a, b) => see.indexOf(a.id) - see.indexOf(b.id))
              .map((page) => (
                <li key={page.id}>
                  <GuideLink page={page.id}>{page.title}</GuideLink> <small>{page.group}</small>
                </li>
              ))}
          </ul>
        </nav>
      )}
    </article>
  );
}

function Term({ name, mark, unit = '', about, page }: GuideTerm) {
  const shown =
    mark === undefined ? (
      name
    ) : (
      <>
        <span aria-hidden="true">{mark}</span>
        <span className="visually-hidden">{name}</span>
      </>
    );

  return (
    <div>
      <dt>
        {page === undefined ? shown : <GuideLink page={page}>{shown}</GuideLink>}
        {unit !== '' && <small> {unit}</small>}
      </dt>
      <dd>{about}</dd>
    </div>
  );
}
