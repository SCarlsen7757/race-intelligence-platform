import { readFileSync } from 'node:fs';
import { CAR_CLASSES } from './app/names.gen.ts';

/** Classes of RaceRoom that count as one on the pages. */
export interface ClassGroup {
  readonly name: string;
  /** RaceRoom's own, the lowest first. There is always one. */
  readonly ids: readonly string[];
}

/** What whoever runs the server can choose, in `dashboard.json`. */
export interface Settings {
  readonly carClasses: readonly ClassGroup[];
}

const plain = (name: string) => name.trim().toLowerCase();
const IDS: ReadonlyMap<string, string> = new Map(
  [...CAR_CLASSES].map(([id, name]) => [plain(name), id]),
);

const isObject = (value: unknown): value is object =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

/**
 * Throws when it is not the right kind of file. A name in it that cannot be used is skipped, and is one of the problems.
 */
export function parseSettings(text: string): { settings: Settings; problems: readonly string[] } {
  // Some editors on Windows begin a file with a mark that is no JSON.
  const json: unknown = JSON.parse(text.replace(/^\uFEFF/, ''));
  if (!isObject(json) || !('carClasses' in json) || !isObject(json.carClasses)) {
    throw new Error('it needs a "carClasses" with a list of names for each class');
  }

  const problems: string[] = [];
  const taken = new Map<string, string>();
  const carClasses = Object.entries(json.carClasses).flatMap(
    ([name, members]: [string, unknown]) => {
      if (!Array.isArray(members)) {
        throw new Error(`"${name}" needs a list of names`);
      }

      const ids = members.flatMap((member: unknown) => {
        const id = typeof member === 'string' ? IDS.get(plain(member)) : undefined;
        const other = id === undefined ? undefined : taken.get(id);
        if (id === undefined || other !== undefined) {
          problems.push(
            id === undefined
              ? `RaceRoom has no class ${JSON.stringify(member)}`
              : `${JSON.stringify(member)} is in "${other}" already`,
          );
          return [];
        }

        taken.set(id, name);
        return [id];
      });

      return ids.length === 0 ? [] : [{ name, ids: ids.sort((a, b) => Number(a) - Number(b)) }];
    },
  );

  return { settings: { carClasses }, problems };
}

const readIfThere = (path: string): string | null => {
  try {
    return readFileSync(path, 'utf8');
  } catch (error) {
    if ((error as NodeJS.ErrnoException).code === 'ENOENT') {
      return null;
    }

    throw error;
  }
};

/**
 * The settings as they are now, read again every time, so that a change needs no restart.
 *
 * A file that cannot be used never stops the pages: what was there before still counts. The log says so, once for each
 * change.
 *
 * @param own May not be there.
 * @param usual Those that come with the dashboard, for as long as there are no others.
 */
export function settingsReader(
  own: string,
  usual: string,
  log: (message: string) => void,
): () => Settings {
  const { settings: standard } = parseSettings(readFileSync(usual, 'utf8'));
  let settings = standard;
  let said: string | undefined;
  const say = (...messages: string[]) => {
    const all = messages.join('\n');
    if (all !== said) {
      said = all;
      log(all);
    }
  };

  return () => {
    try {
      const text = readIfThere(own);
      if (text === null) {
        settings = standard;
        say(`settings: the usual ones, because there is no ${own}`);
      } else {
        const { settings: now, problems } = parseSettings(text);
        settings = now;
        say(
          `settings: from ${own}, with ${now.carClasses.map(({ name, ids }) => `${name} (${ids.length})`).join(', ') || 'no classes that count as one'}`,
          ...problems.map((problem) => `settings: ${problem}, so it is left out`),
        );
      }
    } catch (error) {
      say(
        `settings: ${own} cannot be used, so those from before still count: ${error instanceof Error ? error.message : String(error)}`,
      );
    }

    return settings;
  };
}

/** For a script in a page, which a `</script>` in a name would otherwise end. */
export const configScript = (config: RipConfig): string =>
  `window.__RIP_CONFIG__=${JSON.stringify(config).replaceAll('<', '\\u003c')}`;
