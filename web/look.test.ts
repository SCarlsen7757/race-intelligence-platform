import { globSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

/** The old pit wall, until it is removed. */
const OLD = /[\\/](legacy\.css|panels[\\/]|chart[\\/]colours\.ts)/;

const files = (pattern: string) =>
  globSync(pattern, { cwd: __dirname })
    .filter((path) => !/node_modules|dist|\.test\.|\.gen\./.test(path) && !OLD.test(path))
    .map((path) => ({
      path: path.replaceAll('\\', '/'),
      text: readFileSync(resolve(__dirname, path), 'utf8').replaceAll(/\/\*[\s\S]*?\*\//g, ''),
    }));

const stylesheets = [...files('packages/*/src/**/*.css'), ...files('apps/*/app/**/*.css')];
const code = [...files('packages/*/src/**/*.{ts,tsx}'), ...files('apps/*/app/**/*.{ts,tsx}')];

/** Where a colour or a size is given its name. Everything else uses the name. */
const NAMES = /\/(tokens|channels)\.css$/;

/** Every place that breaks a rule, so that a failing test says where. */
const breaks = (of: { path: string; text: string }[], rule: RegExp) =>
  of.flatMap(({ path, text }) =>
    [...text.matchAll(rule)].map((match) => `${path}: ${match[0].trim()}`),
  );

/** docs/design.md says why. */
describe('the look of every page', () => {
  it('looks at the dashboard and the admin portal', () => {
    const paths = stylesheets.map(({ path }) => path);
    expect(paths).toContain('packages/shared/src/race/race.css');
    expect(paths).toContain('apps/admin/app/styles.css');
    expect(code.length).toBeGreaterThan(50);
  });

  it('has sharp corners', () => {
    expect(breaks(stylesheets, /border(-\w+)*-radius:(?! 0;)[^;]+;/g)).toEqual([]);
  });

  it('has no shadows, gradients or blur', () => {
    expect(
      breaks(stylesheets, /[^\n]*(\bbox-shadow|text-shadow|gradient\(|filter:)[^\n]*/g),
    ).toEqual([]);
  });

  it('has no labels in capitals and one font', () => {
    expect(breaks(stylesheets, /text-transform:[^;]+;|font-family:[^;]+;/g)).toEqual([]);
  });

  it('takes every colour from the palette', () => {
    const colour =
      /#[\da-f]{3,8}\b|\b(rgb|hsl|hwb|lab|lch|oklab|oklch)a?\(|: (white|black|red|green|blue|yellow|orange|purple|gr[ae]y)\b/gi;
    const others = stylesheets.filter(({ path }) => !NAMES.test(path));
    expect(breaks(others, colour)).toEqual([]);
    expect(breaks(code, /['"`](#[\da-f]{3,8}\b|(rgb|hsl|oklch)a?\()/gi)).toEqual([]);
  });

  // The circle is a drawing, so its text is as large as the drawing makes it.
  it('takes every size of text from the palette', () => {
    const rules = stylesheets.flatMap(({ path, text }) =>
      [...text.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
        .filter(([, selector]) => !selector!.includes('.doom__circle'))
        .map(([, , body]) => ({ path, text: body! })),
    );
    expect(breaks(rules, /font-size: (?!var\()[^;]+;/g)).toEqual([]);
  });
});
