import type { GuidePage, GuideTerm } from './page';

export interface Found {
  readonly page: GuidePage;
  /** What on the page it was, when that is not its title. */
  readonly term: GuideTerm | null;
}

const textOf = ({ name, unit = '', about }: GuideTerm) => `${name} ${unit} ${about}`;

/** The pages with all of these words, those that are about them first. */
export function searchPages(pages: readonly GuidePage[], text: string): readonly Found[] {
  const words = text.toLowerCase().split(/\s+/).filter(Boolean);
  if (words.length === 0) {
    return [];
  }

  const has = (where: string) => {
    const lower = where.toLowerCase();
    return words.every((word) => lower.includes(word));
  };

  return pages
    .flatMap((page): (Found & { rank: number })[] => {
      const { title, about, group, sections } = page;
      if (has(title)) {
        // Lap time comes before Lap times.
        const isAll = title.toLowerCase() === words.join(' ');
        return [{ page, term: null, rank: isAll ? -1 : 0 }];
      }

      const terms = sections.flatMap((section) => section.terms ?? []);
      const term = terms.find(({ name }) => has(name)) ?? terms.find((each) => has(textOf(each)));
      const all = [
        title,
        about,
        group,
        ...sections.flatMap(({ heading = '', text: said = '' }) => [heading, said]),
        ...terms.map(textOf),
      ].join(' ');
      // The page that explains a word comes before one that only uses it.
      return term !== undefined && has(term.name)
        ? [{ page, term, rank: 1 }]
        : has(`${title} ${about}`)
          ? [{ page, term: null, rank: 2 }]
          : term !== undefined
            ? [{ page, term, rank: 3 }]
            : has(all)
              ? [{ page, term: null, rank: 4 }]
              : [];
    })
    .sort((a, b) => a.rank - b.rank)
    .map(({ page, term }) => ({ page, term }));
}
