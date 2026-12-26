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

interface Declaration {
  readonly path: string;
  readonly name: string;
  readonly value: string;
}

const declarations = (...of: { path: string; text: string }[]): Declaration[] =>
  of.flatMap(({ path, text }) =>
    [...text.matchAll(/(?<=[{;]\s*)([\w-]+)\s*:\s*([^;{}]+?)\s*(?=[;}])/g)].map(
      ([, name, value]) => ({ path, name: name!, value: value!.replaceAll(/\s+/g, ' ') }),
    ),
  );

const example = (text: string) => declarations({ path: 'an example', text: `a { ${text}; }` });

const without = (allowed: RegExp) => (of: Declaration[], rest: RegExp) =>
  of
    .filter(({ value }) => rest.test(value.replaceAll(allowed, '')))
    .map(({ path, name, value }) => `${path}: ${name}: ${value}`);

/**
 * What follows its text, its pane or the window has its space in `em`, `cq` or `vh`. -1px is for two
 * edges that are one.
 */
const badSpaces = (all: Declaration[]) =>
  without(/var\(--(space-\d+|pane-space|name|fit)(, 1)?\)|(?<![\w.-])(0px|-1px)\b/g)(
    all.filter(({ name }) => /^(margin|padding|(row-|column-)?gap|--pane-space)(-|$)/.test(name)),
    /var\(|\d(px|r\w+|pt|pc|cm|mm|in)\b/,
  );

const COLOUR = /var\(--(ink|muted|rule|grid|ground|surface|error|reference)\)/g;
const badLines = (all: Declaration[]) =>
  without(COLOUR)(
    all.filter(({ name }) =>
      /^border(-(top|right|bottom|left|block|inline)(-(start|end))?)?(-width)?$/.test(name),
    ),
    /var\(|thin|medium|thick|(?<![\w.])(?![012]px\b|0(?![\w.]))\.?\d/,
  );

const badWeights = (all: Declaration[]) =>
  without(/^(normal|inherit|var\(--(strong|heavy)\))$/g)(
    all.filter(({ name }) => name === 'font-weight'),
    /./,
  );

/** Every place that breaks a rule, so that a failing test says where. */
const breaks = (of: { path: string; text: string }[], rule: RegExp) =>
  of.flatMap(({ path, text }) =>
    [...text.matchAll(rule)].map((match) => `${path}: ${match[0].trim()}`),
  );

/** docs/design.md says why, and docs/frontend.md how. */
describe('the look of every page', () => {
  it('looks at every app', () => {
    const paths = stylesheets.map(({ path }) => path);
    expect(paths).toContain('packages/shared/src/race/race.css');
    expect(paths).toContain('apps/admin/app/styles.css');
    expect(paths).toContain('apps/home/app/styles.css');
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
    expect(badSpaces(declarations(...stylesheets))).toEqual([]);
    expect(
      badSpaces(example('gap: 9px; padding:0 .5rem; margin: 0 -9px; --pane-space: 10px')),
    ).toHaveLength(4);
    expect(badSpaces(example('padding:\n    0\n    5px; row-gap: var(--row)'))).toHaveLength(2);
    expect(badSpaces(example('margin: 0px -1px; gap: 0.2em var(--space-4)'))).toEqual([]);
  });

  it('measures the window by the text of the reader, as the code does', () => {
    expect(breaks(stylesheets, /@media[^{]*\dpx[^{]*/g)).toEqual([]);
    expect(breaks(code, /matchMedia\([^)]*\dpx|innerWidth\s*[<>]/g)).toEqual([]);
  });

  it('has lines of one pixel, or two for what stands out', () => {
    expect(badLines(declarations(...stylesheets))).toEqual([]);
    expect(
      badLines(
        example(
          'border: 1.5px solid; border-width: 1px 0.2px; border-top: .25rem solid; border: var(--line) solid; border-left: thick solid',
        ),
      ),
    ).toHaveLength(5);
    expect(badLines(example('border: 2px solid var(--ink); border-top: 0'))).toEqual([]);
  });

  it('has three weights of text', () => {
    expect(badWeights(declarations(...stylesheets))).toEqual([]);
    expect(badWeights(example('font-weight:500; font-weight:\n bold'))).toHaveLength(2);
    expect(badWeights(example('font-weight:normal; font-weight: var(--heavy)'))).toEqual([]);
  });

  // Where a bar begins is data, and not a space.
  it('is not worked around in the code', () => {
    const styles =
      /(border\w*Radius|\w+Shadow|textTransform|font(Family|Size|Weight)|(margin|padding)\w*|gap|(row|column)Gap)['"]?:(?! share\()|\d+px \$\{/g;
    expect(breaks(code, styles)).toEqual([]);
  });
});
