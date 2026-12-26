import type { Chart, Size } from './catalogue';
import { chartsOf, leastSize, MOST_CHARTS, MOST_DEEP, splitOf, type Pane, type Part } from './pane';
import { LAYOUT_VERSION, LONGEST_NAME } from './TabStore';
import { leastOf } from './useLayout';

/** What a layout has to know about a chart, whatever session is on screen. */
export type KnownChart = Pick<
  Chart<never>,
  'id' | 'name' | 'subject' | 'about' | 'needs' | 'least' | 'leastWith' | 'parts' | 'usual'
>;

/** A tab that is on its way in or out. */
export interface LayoutTab {
  readonly name: string;
  readonly pane: Pane;
}

/** What a layout is for. */
export interface LayoutPlace {
  /** Such as `raceroom/live`. The charts of another one are not the same. */
  readonly screen: string;
  readonly charts: readonly KnownChart[];
  /** The room for the charts of a tab, in pixels. */
  readonly room: Size;
}

export interface ReadLayout {
  /** Empty when there is a problem. */
  readonly tabs: readonly LayoutTab[];
  /** Why it cannot be used: what is wrong, and where. */
  readonly problems: readonly string[];
  /** What is not as it was perhaps meant, but does no harm. */
  readonly notes: readonly string[];
}

export const MOST_TABS = 100;
/** In letters, for all of it. Far more than any layout has. */
export const LONGEST_TEXT = 500_000;
/** In one chart, or in one row or column. */
const LONGEST_LIST = 100;
/** Of what can be the beginning of the JSON in a text. */
const MOST_TRIES = 200;
/** Of what is wrong. Nobody reads more. */
const MOST_SAID = 30;
/** Longer than any name, so nothing was meant by it. */
const LONGEST_WORD = 40;
/** Of what the largest in a row or column gets. Anything smaller is made this large, and is still too small to see. */
const LEAST_SHARE = 1e-6;

/**
 * A layout from a file, or from what somebody has pasted, such as the whole answer of an AI.
 *
 * Unlike what is saved in the browser it is read strictly, because whoever made it is still there to
 * put it right. So every problem says where it is, and what was perhaps meant.
 */
export function readLayout(text: string, place: LayoutPlace): ReadLayout {
  if (text.length > LONGEST_TEXT) {
    return { tabs: [], problems: ['This is too long to be a layout.'], notes: [] };
  }

  const found = findJson(text);
  if ('problem' in found) {
    return { tabs: [], problems: [found.problem], notes: [] };
  }

  const reader = new Reader(place);
  const tabs = reader.layout(found.value);
  const { problems, notes } = reader;
  return {
    tabs: problems.length === 0 ? tabs : [],
    problems: firstOf(problems),
    notes: firstOf(notes),
  };
}

const firstOf = (all: readonly string[]): readonly string[] =>
  all.length <= MOST_SAID
    ? all
    : [...all.slice(0, MOST_SAID), `And ${all.length - MOST_SAID} more like these.`];

/** The last layout in a text, because an answer can begin with the one before. */
function findJson(text: string): { readonly value: unknown } | { readonly problem: string } {
  try {
    return { value: JSON.parse(text) };
  } catch {
    // There is something around it.
  }

  const { found, isCut } = jsonIn(text);
  if (isCut) {
    return { problem: 'The JSON is not complete. It stops before its last bracket.' };
  }

  const last = found.at(-1);
  if (last === undefined) {
    return { problem: 'There is no JSON with a layout in this text.' };
  }

  try {
    return { value: JSON.parse(last) };
  } catch (error) {
    return { problem: `This is not valid JSON. ${(error as Error).message}` };
  }
}

/** An object with a name in it, or a list. Words in brackets are not meant to be JSON. */
const BEGINNING = /\{\s*"(?:[^"\\]|\\.){0,60}"\s*:|\[\s*(?:[[{"\d-]|true|false|null)/g;
/** What a whole layout has at least one of. A single chart that is talked about has none. */
const LAYOUT_WORD = /"(tabs|pane|split)"/;

/** The layouts in a text, each from its first bracket to its last. */
function jsonIn(text: string): {
  readonly found: readonly string[];
  /** Whether one of them has no end. What is inside it looks like a layout too, but is not all of it. */
  readonly isCut: boolean;
} {
  const found: string[] = [];
  let from = 0;
  for (let tries = 0; tries < MOST_TRIES; tries++) {
    BEGINNING.lastIndex = from;
    const at = BEGINNING.exec(text)?.index;
    if (at === undefined) {
      break;
    }

    const end = endOf(text, at);
    if (LAYOUT_WORD.test(text.slice(at, end ?? undefined))) {
      if (end === null) {
        return { found, isCut: true };
      }
      found.push(text.slice(at, end));
    }
    from = end ?? at + 1;
  }

  return { found, isCut: false };
}

function endOf(text: string, from: number): number | null {
  let depth = 0;
  let isString = false;
  for (let at = from; at < text.length; at++) {
    const char = text[at];
    if (isString) {
      if (char === '\\') {
        at++;
      } else if (char === '"') {
        isString = false;
      }
    } else if (char === '"') {
      isString = true;
    } else if (char === '{' || char === '[') {
      depth++;
    } else if ((char === '}' || char === ']') && --depth === 0) {
      return at + 1;
    }
  }

  return null;
}

/** For a message. Only the kind of what can be long or deep. */
function say(value: unknown): string {
  if (typeof value === 'string') {
    return JSON.stringify(value.length > LONGEST_WORD ? `${value.slice(0, LONGEST_WORD)}…` : value);
  }

  return Array.isArray(value)
    ? 'a list'
    : typeof value === 'object' && value !== null
      ? 'an object'
      : JSON.stringify(value);
}

type Fields = Readonly<Record<string, unknown>>;

const isObject = (value: unknown): value is Fields =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const SIZE = ['size'];
const NO_MORE: readonly string[] = [];

/** Of a part. It can also be written on the pane in it. */
function sizeOf(part: unknown): unknown {
  if (!isObject(part)) {
    return undefined;
  }

  return part.size ?? (isObject(part.pane) ? part.pane.size : undefined);
}

class Reader {
  readonly problems: string[] = [];
  readonly notes: string[] = [];

  constructor(private readonly place: LayoutPlace) {}

  layout(value: unknown): readonly LayoutTab[] {
    if (Array.isArray(value)) {
      return this.tabs(value);
    }

    if (!isObject(value)) {
      this.problems.push('This is not a layout. It has to be an object with "tabs".');
      return [];
    }

    if (!this.isForHere(value, '')) {
      return [];
    }

    // One tab, or only what is in it, is also clear enough.
    if (!('tabs' in value)) {
      const rest = Object.entries(value).filter(([key]) => key !== 'version' && key !== 'screen');
      return this.tabs(['pane' in value ? value : { pane: Object.fromEntries(rest) }]);
    }

    this.others(value, '', ['version', 'screen', 'tabs']);
    return this.tabs(value.tabs);
  }

  /** Whether it is for this version and this screen, as far as it says so. */
  private isForHere({ version, screen }: Fields, path: string): boolean {
    if (version !== undefined && version !== LAYOUT_VERSION) {
      this.problems.push(
        `${path}version: this dashboard reads version ${LAYOUT_VERSION}, and this is ${say(version)}.`,
      );
      return false;
    }

    if (screen !== undefined && screen !== this.place.screen) {
      this.problems.push(
        `${path}screen: this layout is for ${say(screen)}, and this screen is "${this.place.screen}". They do not have the same charts.`,
      );
      return false;
    }

    return true;
  }

  private tabs(tabs: unknown): readonly LayoutTab[] {
    if (!Array.isArray(tabs) || tabs.length === 0 || tabs.length > MOST_TABS) {
      this.problems.push(`tabs: this has to be a list of 1 to ${MOST_TABS} tabs.`);
      return [];
    }

    return tabs.flatMap((tab, i) => this.tab(tab, `tabs[${i}]`));
  }

  private tab(value: unknown, path: string): readonly LayoutTab[] {
    if (!isObject(value) || !('pane' in value)) {
      this.problems.push(`${path}: a tab has a "name" and a "pane".`);
      return [];
    }

    if (!this.isForHere(value, `${path}.`)) {
      return [];
    }

    this.others(value, path, ['name', 'pane', 'version', 'screen']);
    const pane = this.pane(value.pane, `${path}.pane`, 0, NO_MORE);
    if (pane === null) {
      return [];
    }

    const { length } = chartsOf(pane);
    if (length > MOST_CHARTS) {
      this.problems.push(`${path}: there are ${length} charts, and ${MOST_CHARTS} is the most.`);
      return [];
    }

    const { charts, room } = this.place;
    const least = leastSize(pane, leastOf(new Map(charts.map((chart) => [chart.id, chart]))));
    if (least.width > room.width || least.height > room.height) {
      this.notes.push(
        `${path}: it needs ${least.width} x ${least.height} pixels, and this window has room for ${Math.floor(room.width)} x ${Math.floor(room.height)}. You have to scroll to see all of it.`,
      );
    }

    const name = typeof value.name === 'string' ? value.name.trim().slice(0, LONGEST_NAME) : '';
    return [{ name: name === '' ? 'New tab' : name, pane }];
  }

  /** `more` is what it can have besides what it is made of. */
  private pane(value: unknown, path: string, depth: number, more: readonly string[]): Pane | null {
    if (!isObject(value) || !('chart' in value || 'split' in value || 'parts' in value)) {
      this.problems.push(`${path}: this has to have a "chart", or a "split" with "parts".`);
      return null;
    }

    if (depth > MOST_DEEP) {
      this.problems.push(`${path}: there are too many rows and columns inside each other.`);
      return null;
    }

    return 'chart' in value ? this.chart(value, path, more) : this.split(value, path, depth, more);
  }

  private chart(value: Fields, path: string, more: readonly string[]): Pane | null {
    const { chart: id, show } = value;
    const chart = this.place.charts.find((each) => each.id === id);
    if (chart === undefined) {
      this.problems.push(
        `${path}: there is no chart ${say(id)}.${this.meant(id, this.place.charts)}`,
      );
      return null;
    }

    this.others(value, path, ['chart', 'show', ...more]);
    if (show == null) {
      return { chart: chart.id };
    }

    const { parts = [] } = chart;
    if (parts.length === 0) {
      this.notes.push(`${path}.show: there is nothing to choose in "${chart.id}".`);
      return { chart: chart.id };
    }

    if (!Array.isArray(show) || show.length === 0 || show.length > LONGEST_LIST) {
      this.problems.push(
        `${path}.show: this has to be a list of 1 to ${LONGEST_LIST} parts. Leave it out to show the usual ones.`,
      );
      return null;
    }

    const unknown = show.filter((part) => !parts.some(({ id }) => id === part));
    for (const part of unknown) {
      this.problems.push(
        `${path}.show: "${chart.id}" has no part ${say(part)}.${this.meant(part, parts)}`,
      );
    }
    return unknown.length > 0 ? null : { chart: chart.id, show: [...new Set(show as string[])] };
  }

  private split(value: Fields, path: string, depth: number, more: readonly string[]): Pane | null {
    const { split: direction, parts } = value;
    this.others(value, path, ['split', 'parts', ...more]);
    const isKnown = direction === 'row' || direction === 'column';
    if (!isKnown) {
      // What is in it is still read, so that everything that is wrong is said at once.
      this.problems.push(`${path}.split: this has to be "row" or "column".`);
    }

    if (!Array.isArray(parts) || parts.length === 0 || parts.length > LONGEST_LIST) {
      this.problems.push(
        `${path}.parts: this has to be a list of what is beside or above each other, with 1 to ${LONGEST_LIST} parts.`,
      );
      return null;
    }

    const sizes = parts.map(sizeOf);
    // Without any sizes, everything gets the same.
    const isEven = sizes.every((size) => size == null);
    // By the largest, so that adding them up cannot go past what a number can be.
    const largest = Math.max(...sizes.filter((size) => typeof size === 'number'));
    const inside = parts.map((part: unknown, i): Part | null => {
      const at = `${path}.parts[${i}]`;
      const hasPane = isObject(part) && 'pane' in part;
      if (hasPane) {
        this.others(part, at, ['size', 'pane']);
      }

      const pane = hasPane
        ? this.pane(part.pane, `${at}.pane`, depth + 1, part.size == null ? SIZE : NO_MORE)
        : this.pane(part, at, depth + 1, SIZE);
      const size = isEven ? 1 : sizes[i];
      if (typeof size !== 'number' || !Number.isFinite(size) || size <= 0) {
        this.problems.push(`${at}.size: this has to be a number above 0.`);
        return null;
      }

      return pane === null
        ? null
        : { size: isEven ? 1 : Math.max(size / largest, LEAST_SHARE), pane };
    });

    return isKnown && inside.every((part) => part !== null)
      ? inside.length === 1
        ? inside[0]!.pane
        : splitOf(direction, inside)
      : null;
  }

  /** What can have been meant. Not worked out for what nobody gets to read. */
  private meant(wrong: unknown, all: Parameters<typeof meant>[1]): string {
    return this.problems.length < MOST_SAID ? meant(wrong, all) : '';
  }

  /** What is written there and means nothing. */
  private others(value: Fields, path: string, known: readonly string[]): void {
    const others = Object.keys(value).filter((key) => !known.includes(key));
    if (others.length > 0) {
      this.notes.push(
        `${path === '' ? '' : `${path}: `}${others.slice(0, 5).map(say).join(', ')} means nothing here, and is left out.`,
      );
    }
  }
}

/** What somebody can have meant by a name that is not there, as the end of a sentence. */
function meant(
  wrong: unknown,
  all: readonly { readonly id: string; readonly name: string }[],
): string {
  if (typeof wrong !== 'string' || wrong === '' || wrong.length > LONGEST_WORD) {
    return '';
  }

  const word = wrong.toLowerCase();
  const near = all
    .map(({ id, name }) => ({
      id,
      far: Math.min(
        ...[id, name.toLowerCase(), ...id.split('-')].map((each) => distance(word, each)),
      ),
    }))
    .filter(({ far }) => far <= Math.max(1, Math.floor(word.length * 0.4)))
    .sort((a, b) => a.far - b.far)
    .slice(0, 3)
    .map(({ id }) => `"${id}"`);
  return near.length === 0
    ? ''
    : ` Did you mean ${near.length === 1 ? '' : `${near.slice(0, -1).join(', ')} or `}${near.at(-1)}?`;
}

/** How many letters have to be changed, added or taken away. */
function distance(one: string, other: string): number {
  let row = Array.from({ length: other.length + 1 }, (_, i) => i);
  for (let i = 1; i <= one.length; i++) {
    const next = [i];
    for (let j = 1; j <= other.length; j++) {
      next.push(
        Math.min(
          row[j]! + 1,
          next[j - 1]! + 1,
          row[j - 1]! + (one[i - 1] === other[j - 1] ? 0 : 1),
        ),
      );
    }
    row = next;
  }

  return row.at(-1)!;
}
