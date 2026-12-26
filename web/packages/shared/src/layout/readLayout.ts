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

const MOST_TABS = 20;
/** Of what can be the beginning of the JSON in a text. */
const MOST_TRIES = 200;

/**
 * A layout from a file, or from what somebody has pasted, such as the whole answer of an AI.
 *
 * Unlike what is saved in the browser it is read strictly, because whoever made it is still there to
 * put it right. So every problem says where it is, and what was perhaps meant.
 */
export function readLayout(text: string, place: LayoutPlace): ReadLayout {
  const found = findJson(text);
  if ('problem' in found) {
    return { tabs: [], problems: [found.problem], notes: [] };
  }

  const reader = new Reader(place);
  const tabs = reader.layout(found.value);
  const { problems, notes } = reader;
  return { tabs: problems.length === 0 ? tabs : [], problems, notes };
}

/** The last layout in a text, because an answer can begin with the one before. */
function findJson(text: string): { readonly value: unknown } | { readonly problem: string } {
  try {
    return { value: JSON.parse(text) };
  } catch {
    // There is something around it.
  }

  // A word in braces is not meant to be one, and neither is a single chart that is talked about.
  const objects = objectsIn(text).filter((object) => /"(tabs|pane|split)"/.test(object));
  const last = objects.at(-1);
  if (last === undefined) {
    return {
      problem: /[{[]\s*"/.test(text)
        ? 'The JSON is not complete. It stops before its last }.'
        : 'There is no JSON with a layout in this text.',
    };
  }

  try {
    return { value: JSON.parse(last) };
  } catch (error) {
    return { problem: `This is not valid JSON. ${(error as Error).message}` };
  }
}

/** Everything between a { and the } that belongs to it. */
function objectsIn(text: string): readonly string[] {
  const objects: string[] = [];
  let at = text.indexOf('{');
  for (let tries = 0; at >= 0 && tries < MOST_TRIES; tries++) {
    const end = endOf(text, at);
    if (end !== null) {
      objects.push(text.slice(at, end));
    }
    at = text.indexOf('{', end ?? at + 1);
  }

  return objects;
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
    } else if (char === '{') {
      depth++;
    } else if (char === '}' && --depth === 0) {
      return at + 1;
    }
  }

  return null;
}

type Fields = Readonly<Record<string, unknown>>;

const isObject = (value: unknown): value is Fields =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

class Reader {
  readonly problems: string[] = [];
  readonly notes: string[] = [];

  constructor(private readonly place: LayoutPlace) {}

  layout(value: unknown): readonly LayoutTab[] {
    // One tab, or only what is in it, is also clear enough.
    const whole: Fields = Array.isArray(value)
      ? { tabs: value }
      : isObject(value) && !('tabs' in value)
        ? { tabs: ['pane' in value ? value : { pane: value }] }
        : (value as Fields);
    if (!isObject(value) && !Array.isArray(value)) {
      this.problems.push('This is not a layout. It has to be an object with "tabs".');
      return [];
    }

    const { version = LAYOUT_VERSION, screen = this.place.screen, tabs } = whole;
    if (version !== LAYOUT_VERSION) {
      this.problems.push(
        `version: this dashboard reads version ${LAYOUT_VERSION}, and this is ${JSON.stringify(version)}.`,
      );
      return [];
    }

    if (screen !== this.place.screen) {
      this.problems.push(
        `screen: this layout is for ${JSON.stringify(screen)}, and this screen is "${this.place.screen}". They do not have the same charts.`,
      );
      return [];
    }

    if (!Array.isArray(tabs) || tabs.length === 0 || tabs.length > MOST_TABS) {
      this.problems.push(`tabs: this has to be a list of 1 to ${MOST_TABS} tabs.`);
      return [];
    }

    this.others(whole, '', ['version', 'screen', 'tabs']);
    return tabs.flatMap((tab, i) => this.tab(tab, `tabs[${i}]`));
  }

  private tab(value: unknown, path: string): readonly LayoutTab[] {
    if (!isObject(value) || !('pane' in value)) {
      this.problems.push(`${path}: a tab has a "name" and a "pane".`);
      return [];
    }

    this.others(value, path, ['name', 'pane', 'version', 'screen']);
    const pane = this.pane(value.pane, `${path}.pane`, 0);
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

  private pane(value: unknown, path: string, depth: number): Pane | null {
    if (!isObject(value) || !('chart' in value || 'split' in value || 'parts' in value)) {
      this.problems.push(`${path}: this has to have a "chart", or a "split" with "parts".`);
      return null;
    }

    if (depth > MOST_DEEP) {
      this.problems.push(`${path}: there are too many rows and columns inside each other.`);
      return null;
    }

    return 'chart' in value ? this.chart(value, path) : this.split(value, path, depth);
  }

  private chart(value: Fields, path: string): Pane | null {
    const { chart: id, show } = value;
    const chart = this.place.charts.find((each) => each.id === id);
    if (chart === undefined) {
      this.problems.push(
        `${path}: there is no chart ${JSON.stringify(id)}.${meant(id, this.place.charts)}`,
      );
      return null;
    }

    this.others(value, path, ['chart', 'show', 'size']);
    if (show == null) {
      return { chart: chart.id };
    }

    const { parts = [] } = chart;
    if (parts.length === 0) {
      this.notes.push(`${path}.show: there is nothing to choose in "${chart.id}".`);
      return { chart: chart.id };
    }

    if (!Array.isArray(show) || show.length === 0) {
      this.problems.push(
        `${path}.show: this has to be a list of one or more parts. Leave it out to show the usual ones.`,
      );
      return null;
    }

    const unknown = show.filter((part) => !parts.some(({ id }) => id === part));
    this.problems.push(
      ...unknown.map(
        (part) =>
          `${path}.show: "${chart.id}" has no part ${JSON.stringify(part)}.${meant(part, parts)}`,
      ),
    );
    return unknown.length > 0 ? null : { chart: chart.id, show: [...new Set(show as string[])] };
  }

  private split(value: Fields, path: string, depth: number): Pane | null {
    const { split: direction, parts } = value;
    this.others(value, path, ['split', 'parts', 'size']);
    if (direction !== 'row' && direction !== 'column') {
      this.problems.push(`${path}.split: this has to be "row" or "column".`);
      return null;
    }

    if (!Array.isArray(parts) || parts.length === 0) {
      this.problems.push(`${path}.parts: this has to be a list of what is in the ${direction}.`);
      return null;
    }

    // Without any sizes, everything gets the same.
    const isEven = parts.every((part) => !isObject(part) || part.size == null);
    const inside = parts.map((part: unknown, i): Part | null => {
      const at = `${path}.parts[${i}]`;
      const hasPane = isObject(part) && 'pane' in part;
      if (hasPane) {
        this.others(part, at, ['size', 'pane']);
      }

      const pane = this.pane(hasPane ? part.pane : part, hasPane ? `${at}.pane` : at, depth + 1);
      const size = isEven ? 1 : (part as Fields | null)?.size;
      if (typeof size !== 'number' || !(size > 0)) {
        this.problems.push(`${at}.size: this has to be a number above 0.`);
        return null;
      }

      return pane === null ? null : { size, pane };
    });

    return inside.every((part) => part !== null)
      ? inside.length === 1
        ? inside[0]!.pane
        : splitOf(direction, inside)
      : null;
  }

  /** What is written there and means nothing. */
  private others(value: Fields, path: string, known: readonly string[]): void {
    const others = Object.keys(value).filter((key) => !known.includes(key));
    if (others.length > 0) {
      this.notes.push(
        `${path === '' ? '' : `${path}: `}${others.map((key) => JSON.stringify(key)).join(', ')} means nothing here, and is left out.`,
      );
    }
  }
}

/** What somebody can have meant by a name that is not there, as the end of a sentence. */
function meant(
  wrong: unknown,
  all: readonly { readonly id: string; readonly name: string }[],
): string {
  if (typeof wrong !== 'string' || wrong === '') {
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
