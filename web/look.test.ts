import { globSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { describe, expect, it } from 'vitest';

const files = (pattern: string) =>
  globSync(pattern, { cwd: __dirname })
    .map((path) => path.replaceAll('\\', '/'))
    .filter((path) => !/\.(test|gen)\.tsx?$/.test(path))
    .map((path) => ({
      path,
      text: readFileSync(resolve(__dirname, path), 'utf8').replaceAll(/\/\*[\s\S]*?\*\//g, ''),
    }));

const stylesheets = [...files('packages/*/src/**/*.css'), ...files('apps/*/app/**/*.css')];
const code = [...files('packages/*/src/**/*.{ts,tsx}'), ...files('apps/*/app/**/*.{ts,tsx}')];

/** Where a colour or a size is given its name. Everything else uses the name. */
const NAMES = /\/(tokens|channels)\.css$/;

/** Every colour that has a name in CSS. */
const NAMED =
  'aliceblue antiquewhite aqua aquamarine azure beige bisque black blanchedalmond blue blueviolet brown burlywood cadetblue chartreuse chocolate coral cornflowerblue cornsilk crimson cyan darkblue darkcyan darkgoldenrod darkgray darkgreen darkgrey darkkhaki darkmagenta darkolivegreen darkorange darkorchid darkred darksalmon darkseagreen darkslateblue darkslategray darkslategrey darkturquoise darkviolet deeppink deepskyblue dimgray dimgrey dodgerblue firebrick floralwhite forestgreen fuchsia gainsboro ghostwhite gold goldenrod gray green greenyellow grey honeydew hotpink indianred indigo ivory khaki lavender lavenderblush lawngreen lemonchiffon lightblue lightcoral lightcyan lightgoldenrodyellow lightgray lightgreen lightgrey lightpink lightsalmon lightseagreen lightskyblue lightslategray lightslategrey lightsteelblue lightyellow lime limegreen linen magenta maroon mediumaquamarine mediumblue mediumorchid mediumpurple mediumseagreen mediumslateblue mediumspringgreen mediumturquoise mediumvioletred midnightblue mintcream mistyrose moccasin navajowhite navy oldlace olive olivedrab orange orangered orchid palegoldenrod palegreen paleturquoise palevioletred papayawhip peachpuff peru pink plum powderblue purple rebeccapurple red rosybrown royalblue saddlebrown salmon sandybrown seagreen seashell sienna silver skyblue slateblue slategray slategrey snow springgreen steelblue tan teal thistle tomato turquoise violet wheat white whitesmoke yellow yellowgreen'.split(
    ' ',
  );

const rule = (text: string) => ({ path: 'an example', text });

/** Every place that breaks a rule, so that a failing test says where. */
const breaks = (of: { path: string; text: string }[], rule: RegExp) =>
  of.flatMap(({ path, text }) =>
    [...text.matchAll(rule)].map((match) => `${path}: ${match[0].trim()}`),
  );

/** docs/design.md says why, and docs/frontend.md how. */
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
    expect(
      breaks(
        stylesheets,
        /text-transform:[^;]+;|font-family:[^;]+;|(?<![\w-])font:(?! inherit;|\s+var\(--normal\))[^;]+;/g,
      ),
    ).toEqual([]);
  });

  it('takes every colour from the palette', () => {
    const colour = new RegExp(
      `[\\w-]+:[^;{}]*(#[\\da-f]{3,8}\\b|\\b(rgb|hsl|hwb|lab|lch|oklab|oklch)a?\\(|(?<![\\w-])(${NAMED.join('|')})(?![\\w-]))[^;{}]*;`,
      'gi',
    );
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

  it('takes every space from the scale', () => {
    const lengths = '(?!0(px)? *[;,)])(?<![\\w.-])\\d*\\.?\\d+(px|rem|pt|cm)\\b';
    const spaces = new RegExp(
      `(?<![\\w-])(margin|padding|(row-|column-)?gap)[\\w-]*:[^;{}]*${lengths}[^;{}]*;`,
      'g',
    );
    expect(breaks(stylesheets, spaces)).toEqual([]);
    expect(breaks(['a { gap: 9px; }', 'a { padding: 0 0.5rem; }'].map(rule), spaces)).toHaveLength(
      2,
    );
    expect(breaks(['a { margin: 0 -1px; }', 'a { gap: 0.2em; }'].map(rule), spaces)).toEqual([]);
  });

  it('has lines of one pixel, or two for what stands out', () => {
    const borders = /(?<![\w-])border(-\w+)*:[^;{}]*?(?<![\w-])(?![12]px|0)[\d.]+px[^;{}]*;/g;
    expect(breaks(stylesheets, borders)).toEqual([]);
    expect(breaks(['a { border-left: 1.5px solid red; }'].map(rule), borders)).toHaveLength(1);
  });

  it('has three weights of text', () => {
    const weights = /font-weight: (?!(normal|inherit|var\(--(strong|heavy)\));)[^;]+;/g;
    expect(breaks(stylesheets, weights)).toEqual([]);
  });

  it('is not worked around in the code', () => {
    const styles =
      /(border\w*Radius|\w+Shadow|textTransform|font(Family|Size|Weight)|(margin|padding)\w*|gap)['"]?: *['"`\d]|\d+px \$\{/g;
    expect(breaks(code, styles)).toEqual([]);
  });
});
