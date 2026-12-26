import { describe, expect, it } from 'vitest';
import { layoutText, problemsText, textForAi } from './layoutText';
import type { Pane, SplitPane } from './pane';
import { readLayout, type KnownChart, type LayoutPlace } from './readLayout';

const chart = (id: string, name: string, parts: readonly string[] = []): KnownChart => ({
  id,
  name,
  subject: 'Things',
  about: `About ${name}.`,
  least: { width: 300, height: 200 },
  parts: parts.map((part) => ({ id: part, name: part, about: `About ${part}.` })),
});
const PLACE: LayoutPlace = {
  screen: 'game/live',
  charts: [
    chart('timing', 'Timing'),
    chart('tyre-wear', 'Tyre wear'),
    chart('engine', 'Engine', ['water', 'oil', 'turbo']),
  ],
  room: { width: 1000, height: 500 },
};

const A = { chart: 'timing' };
const B = { chart: 'tyre-wear' };
const row = (...parts: { size?: unknown; pane: unknown }[]) => ({ split: 'row', parts });
const half = (pane: unknown) => ({ size: 1, pane });
const read = (value: unknown) =>
  readLayout(typeof value === 'string' ? value : JSON.stringify(value), PLACE);
const paneOf = (pane: unknown) => read({ tabs: [{ name: 'T', pane }] });

describe('a layout from somebody else', () => {
  it('is the same as when it was saved', () => {
    const tabs = [
      { name: 'One', pane: { split: 'row', parts: [half(A), half(B)] } as Pane },
      { name: 'Two', pane: { chart: 'engine', show: ['turbo', 'water'] } },
    ];
    expect(read(layoutText('game/live', tabs))).toEqual({
      tabs: [
        {
          name: 'One',
          pane: {
            split: 'row',
            parts: [
              { size: 0.5, pane: A },
              { size: 0.5, pane: B },
            ],
          },
        },
        tabs[1],
      ],
      problems: [],
      notes: [],
    });
  });

  it('is found in a whole answer, and the last one counts', () => {
    const json = (pane: unknown) => JSON.stringify({ tabs: [{ name: 'T', pane }] }, null, 2);
    const answer = `You had {this}:\n\`\`\`json\n${json(A)}\n\`\`\`\nHere is the new one, with "{" in it:\n\`\`\`\n${json(B)}\n\`\`\`\nI used { "chart": "tyre-wear" }. Enjoy!`;
    expect(read(answer).tabs).toEqual([{ name: 'T', pane: B }]);
  });

  it('can be one tab, a list of them, or only what is in it', () => {
    expect(read({ name: ' Mine ', pane: A }).tabs).toEqual([{ name: 'Mine', pane: A }]);
    expect(read([{ name: 'Mine', pane: A }]).tabs).toEqual([{ name: 'Mine', pane: A }]);
    expect(read(A).tabs).toEqual([{ name: 'New tab', pane: A }]);
    expect(read({ name: 'N'.repeat(99), pane: A }).tabs[0]!.name).toHaveLength(40);
  });

  it('is put right where it is clear what was meant', () => {
    const even = [
      { size: 0.5, pane: A },
      { size: 0.5, pane: B },
    ];
    // Without sizes, with sizes in anything, and without the pane around a chart.
    expect(paneOf(row({ pane: A }, { pane: B })).tabs[0]!.pane).toEqual(row(...even));
    expect(paneOf(row({ size: 40, pane: A }, { size: 40, pane: B })).tabs[0]!.pane).toEqual(
      row(...even),
    );
    expect(
      paneOf({
        split: 'row',
        parts: [
          { size: 2, ...A },
          { size: 2, ...B },
        ],
      }).tabs[0]!.pane,
    ).toEqual(row(...even));
    // A row in a row, and a row of one.
    expect(paneOf(row(half(A), half(row(half(B), half(A))))).tabs[0]!.pane).toEqual(
      row({ size: 0.5, pane: A }, { size: 0.25, pane: B }, { size: 0.25, pane: A }),
    );
    expect(paneOf(row(half(A))).tabs[0]!.pane).toEqual(A);
  });

  it.each<[unknown, string]>([
    [{ chart: 'tires' }, 'tabs[0].pane: there is no chart "tires". Did you mean "tyre-wear"?'],
    [{ chart: 'Timing' }, 'tabs[0].pane: there is no chart "Timing". Did you mean "timing"?'],
    [{ chart: 'weather' }, 'tabs[0].pane: there is no chart "weather".'],
    [{ chart: 7 }, 'tabs[0].pane: there is no chart 7.'],
    [
      row(half(A), half({ chart: 'engine', show: ['oils', 'water'] })),
      'tabs[0].pane.parts[1].pane.show: "engine" has no part "oils". Did you mean "oil"?',
    ],
    [
      { chart: 'engine', show: [] },
      'tabs[0].pane.show: this has to be a list of 1 to 100 parts. Leave it out to show the usual ones.',
    ],
    [
      { split: 'grid', parts: [half(A), half(B)] },
      'tabs[0].pane.split: this has to be "row" or "column".',
    ],
    [
      row(),
      'tabs[0].pane.parts: this has to be a list of what is beside or above each other, with 1 to 100 parts.',
    ],
    [
      row(half(A), { size: 0, pane: B }),
      'tabs[0].pane.parts[1].size: this has to be a number above 0.',
    ],
    [row(half(A), { pane: B }), 'tabs[0].pane.parts[1].size: this has to be a number above 0.'],
    [{ chart: [[['timing']]] }, 'tabs[0].pane: there is no chart a list.'],
    [
      { chart: 'engine', show: ['x'.repeat(5000)] },
      `tabs[0].pane.show: "engine" has no part "${'x'.repeat(40)}…".`,
    ],
    [null, 'tabs[0].pane: this has to have a "chart", or a "split" with "parts".'],
  ])('that has %j says what is wrong, and where', (pane, problem) => {
    expect(paneOf(pane)).toEqual({ tabs: [], problems: [problem], notes: [] });
  });

  it('says everything that is wrong at once', () => {
    const inside = [half({ chart: 'x' }), { size: 0, pane: B }];
    expect(paneOf({ split: 'grid', parts: inside }).problems).toHaveLength(3);
    const { problems } = paneOf(row(half({ chart: 'x' }), half({ chart: 'engine', show: ['y'] })));
    expect(problems).toHaveLength(2);
    expect(problemsText(problems)).toContain(`- ${problems[1]}`);
  });

  it('is only for its own screen and version', () => {
    const tabs = [{ name: 'T', pane: A }];
    expect(read({ screen: 'game/stored', tabs }).problems[0]).toMatch(/^screen: .*"game\/live"/);
    expect(read({ version: 2, tabs }).problems[0]).toMatch(/^version: .*reads version 1/);
    // Also when it is less than a whole one.
    expect(read({ version: 2, ...A }).problems[0]).toMatch(/^version: /);
    expect(read({ version: 1, screen: 'game/stored', pane: A }).problems[0]).toMatch(/^screen: /);
    expect(read([{ screen: 'game/stored', pane: A }]).problems[0]).toMatch(/^tabs\[0\]\.screen: /);
    expect(read({ version: 1, screen: 'game/live', ...A })).toMatchObject({
      tabs: [{ pane: A }],
      notes: [],
    });
  });

  it('says when there is none, or only half of one', () => {
    expect(read('What do you want to see?').problems[0]).toMatch(/^There is no JSON/);
    expect(read('```{ "tabs": [{ "name": "T", "pane": {').problems[0]).toMatch(/not complete/);
    expect(read('{ "tabs": [{ "name": "T", "pane": { "chart": timing } }] }').problems[0]).toMatch(
      /^This is not valid JSON\. ./,
    );
    expect(read('7').problems[0]).toMatch(/not a layout/);
    expect(read({ tabs: [] }).problems[0]).toMatch(/^tabs: /);
    expect(read({ tabs: [A] }).problems[0]).toMatch(/^tabs\[0\]: /);
  });

  it('is not half used when its end is missing', () => {
    const whole = '{ "tabs": [{ "name": "T", "pane": { "chart": "timing" } }, ';
    for (const text of [
      whole,
      `Here it is:\n${whole}`,
      `[{ "name": "T", "pane": {} }, {`,
      `Here: [null, ${whole}`,
    ]) {
      const { tabs, problems } = read(text);
      expect([tabs, problems.length]).toEqual([[], 1]);
      expect(problems[0]).toMatch(/not complete/);
    }
  });

  it('is judged as a whole, also when it begins with something odd', () => {
    const tab = '{ "name": "T", "pane": { "chart": "timing" } }';
    expect(read(`Here: [null, ${tab}]`).problems).toEqual([
      'tabs[0]: a tab has a "name" and a "pane".',
    ]);
    expect(read(`Here: { "\\u0076ersion": 2, "tabs": [${tab}] }`).problems[0]).toMatch(/^version/);
  });

  it('is found as a list with words around it', () => {
    const list = JSON.stringify([
      { name: 'One', pane: A },
      { name: 'Two', pane: B },
    ]);
    expect(read(`Two of them [see below]:\n${list}\nEnjoy!`).tabs.map(({ name }) => name)).toEqual([
      'One',
      'Two',
    ]);
  });

  it('can have a size on the wrong side of the pane', () => {
    const wrapped = (size: number, pane: object) => ({ pane: { ...pane, size } });
    expect(paneOf({ split: 'row', parts: [wrapped(3, A), wrapped(1, B)] })).toEqual({
      tabs: [{ name: 'T', pane: row({ size: 0.75, pane: A }, { size: 0.25, pane: B }) }],
      problems: [],
      notes: [],
    });
    expect(paneOf({ ...A, size: 3 }).notes).toHaveLength(1);
    expect(paneOf(row({ size: 1, pane: { ...A, size: 3 } }, half(B))).notes).toHaveLength(1);
  });

  it('can have sizes as large as a number can be', () => {
    expect(
      paneOf(row({ size: 1e308, pane: A }, { size: 1e308, pane: B })).tabs[0]!.pane,
    ).toMatchObject({ parts: [{ size: 0.5 }, { size: 0.5 }] });
    const endless = JSON.stringify({ tabs: [{ pane: row(half(A), half(B)) }] });
    expect(read(endless.replace('"size":1', '"size":1e309')).problems[0]).toMatch(/above 0/);
  });

  it('keeps a very small share when it is saved', () => {
    const inner = row({ size: 1, pane: A }, { size: 3000, pane: B });
    const twice = paneOf(row({ size: 1, pane: inner }, { size: 3000, pane: B })).tabs[0]!.pane;
    expect(read(layoutText('game/live', [{ name: 'T', pane: twice }])).problems).toEqual([]);
    expect(paneOf(row(half(A), { size: 1e-300, pane: B })).problems).toEqual([]);

    const pane = paneOf(inner).tabs[0]!.pane;
    const again = read(layoutText('game/live', [{ name: 'T', pane }]));
    expect(again.problems).toEqual([]);
    const { parts } = again.tabs[0]!.pane as SplitPane;
    expect(parts[0]!.size).toBeCloseTo(1 / 3001, 5);
  });

  it('is read quickly, whatever is in it', () => {
    const began = performance.now();
    const many = Array.from({ length: 90_000 }, () => 1);
    expect(paneOf({ chart: 'engine', show: many }).problems).toHaveLength(1);
    expect(paneOf({ split: 'row', parts: many }).problems).toHaveLength(1);
    expect(paneOf({ chart: 'x'.repeat(400_000) }).problems).toHaveLength(1);
    expect(read('['.repeat(400_000)).problems).toHaveLength(1);
    expect(read('{"a":'.repeat(90_000)).problems).toHaveLength(1);
    const wrong = { chart: 'engine', show: Array.from({ length: 100 }, () => 'x') };
    const full = row(...Array.from({ length: 100 }, () => half(wrong)));
    expect(read(Array.from({ length: 8 }, () => ({ pane: full }))).problems).toHaveLength(31);
    expect(read('x'.repeat(500_001)).problems[0]).toMatch(/too long/);
    expect(performance.now() - began).toBeLessThan(2000);
  });

  it('does not say more than anybody reads', () => {
    const { problems } = paneOf(row(...Array.from({ length: 50 }, () => half({ chart: 'x' }))));
    expect(problems).toHaveLength(31);
    expect(problems.at(-1)).toBe('And 20 more like these.');
  });

  it('has limits', () => {
    let deep: unknown = A;
    for (let i = 0; i < 30; i++) {
      deep = { split: i % 2 === 0 ? 'row' : 'column', parts: [half(deep), half(A)] };
    }
    expect(paneOf(deep).problems[0]).toMatch(/too many rows/);
    const sixty = { split: 'column', parts: Array.from({ length: 60 }, () => half(A)) };
    expect(paneOf(row(half(sixty), half(sixty))).problems[0]).toMatch(/120 charts/);
    expect(read(Array.from({ length: 101 }, () => ({ pane: A }))).problems[0]).toMatch(/1 to 100/);
  });

  it('says what means nothing and what does not fit, and can still be used', () => {
    const { tabs, problems, notes } = paneOf({
      ...row(...Array.from({ length: 4 }, () => half({ chart: 'timing', colour: 'red' }))),
      title: 'Timing',
    });
    expect([tabs.length, problems]).toEqual([1, []]);
    expect(notes).toEqual([
      'tabs[0].pane: "title" means nothing here, and is left out.',
      ...[0, 1, 2, 3].map(
        (i) => `tabs[0].pane.parts[${i}].pane: "colour" means nothing here, and is left out.`,
      ),
      'tabs[0]: it needs 1200 x 200 pixels, and this window has room for 1000 x 500. You have to scroll to see all of it.',
    ]);
  });
});

describe('the text for an AI', () => {
  it('says which parts have a place of their own', () => {
    const [first, ...others] = chart('board', 'Board', ['name', 'gap', 'warnings']).parts!;
    const board: KnownChart = {
      ...chart('board', 'Board'),
      parts: [{ ...first!, always: true, fixed: true }, others[0]!, { ...others[1]!, fixed: true }],
    };
    const text = textForAi({ ...PLACE, charts: [board] }, null);
    expect(text).toContain('`name` name (always there, cannot be moved): ');
    expect(text).toContain('`gap` gap: ');
    expect(text).toContain('`warnings` warnings (cannot be moved): ');
  });

  it('has every chart and part, and an example that can be used', () => {
    const text = textForAi(PLACE, null);
    for (const { id, parts = [] } of PLACE.charts) {
      expect(text).toContain(`\`${id}\``);
      parts.forEach((part) => expect(text).toContain(`\`${part.id}\``));
    }
    expect(text).toContain('1000 x 500');
    expect(read(text)).toMatchObject({ tabs: [{ name: 'Example' }], problems: [], notes: [] });
  });

  it('ends with the tab as it is now', () => {
    expect(read(textForAi(PLACE, { name: 'Mine', pane: B })).tabs).toEqual([
      { name: 'Mine', pane: B },
    ]);
  });
});
