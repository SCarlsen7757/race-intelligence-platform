import type { Size } from './catalogue';

/** Something in a chart that can be shown or not, such as a row or a column. */
export interface ChartPart {
  /** Layouts are saved with it, so it never changes. */
  readonly id: string;
  readonly name: string;
  /** What it means, in a sentence. */
  readonly about: string;
  /** The chart makes no sense without it. */
  readonly always?: true;
  /** It has a place of its own, and cannot be moved. */
  readonly fixed?: true;
  /** How wide its column is in text of the normal size, in pixels. */
  readonly width?: number;
}

/** Puts a part where it is declared to be, among those that are there. */
function place(list: readonly string[], id: string, parts: readonly ChartPart[]) {
  const at = (each: string) => parts.findIndex((part) => part.id === each);
  const next = list.findIndex((each) => at(each) > at(id));
  return next < 0 ? [...list, id] : list.toSpliced(next, 0, id);
}

/**
 * What a person has chosen to see, in that order. Null when nothing is chosen, or nothing that this
 * chart has.
 *
 * It can come from a file, so a part that is not known is left out, and one that is always there is
 * put back.
 */
export function chosenParts(
  { parts = [] }: { readonly parts?: readonly ChartPart[] },
  show: readonly string[] | undefined,
): readonly string[] | null {
  if (show === undefined || !parts.some(({ id }) => show.includes(id))) {
    return null;
  }

  const wanted = parts.filter(({ id, always }) => always === true || show.includes(id));
  const free = wanted.filter(({ fixed }) => fixed !== true).map(({ id }) => id);
  return [
    ...wanted.filter(({ fixed }) => fixed === true).map(({ id }) => id),
    ...free
      .filter((id) => !show.includes(id))
      .reduce<readonly string[]>(
        (list, id) => place(list, id, parts),
        [...new Set(show)].filter((id) => free.includes(id)),
      ),
  ];
}

/** Every part, with those that are not shown where they would be. */
export const withHidden = (
  parts: readonly ChartPart[],
  shown: readonly string[],
): readonly ChartPart[] =>
  parts
    .map(({ id }) => id)
    .filter((id) => !shown.includes(id))
    .reduce((list, id) => place(list, id, parts), shown)
    .map((id) => parts.find((part) => part.id === id)!);

/** These parts, in this order. */
export const pick = <Part extends ChartPart>(
  parts: readonly Part[],
  show: readonly string[],
): readonly Part[] => show.flatMap((id) => parts.filter((part) => part.id === id));

export const widthOf = (parts: readonly ChartPart[], show: readonly string[]): number =>
  pick(parts, show).reduce((sum, { width = 0 }) => sum + width, 0);

/** The space to the left and the right of a chart. */
const SIDES = 24;
/** How much narrower a column gets when the text is as small as it can be. */
const NARROWEST = 0.8;

/** The least room for a table with these columns. */
export const leastTable =
  (parts: readonly ChartPart[], height: number) =>
  (show: readonly string[]): Size => ({
    width: Math.max(150, SIDES + Math.ceil(widthOf(parts, show) * NARROWEST)),
    height,
  });
