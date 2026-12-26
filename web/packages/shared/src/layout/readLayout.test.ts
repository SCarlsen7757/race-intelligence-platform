import { describe, expect, it } from 'vitest';
import { layoutText, problemsText, textForAi } from './layoutText';
import type { Pane } from './pane';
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
      'tabs[0].pane.show: this has to be a list of one or more parts. Leave it out to show the usual ones.',
    ],
    [
      { split: 'grid', parts: [half(A), half(B)] },
      'tabs[0].pane.split: this has to be "row" or "column".',
    ],
    [row(), 'tabs[0].pane.parts: this has to be a list of what is in the row.'],
    [
      row(half(A), { size: 0, pane: B }),
      'tabs[0].pane.parts[1].size: this has to be a number above 0.',
    ],
    [row(half(A), { pane: B }), 'tabs[0].pane.parts[1].size: this has to be a number above 0.'],
    [null, 'tabs[0].pane: this has to have a "chart", or a "split" with "parts".'],
  ])('that has %j says what is wrong, and where', (pane, problem) => {
    expect(paneOf(pane)).toEqual({ tabs: [], problems: [problem], notes: [] });
  });

  it('says everything that is wrong at once', () => {
    const { problems } = paneOf(row(half({ chart: 'x' }), half({ chart: 'engine', show: ['y'] })));
    expect(problems).toHaveLength(2);
    expect(problemsText(problems)).toContain(`- ${problems[1]}`);
  });

  it('is only for its own screen and version', () => {
    const tabs = [{ name: 'T', pane: A }];
    expect(read({ screen: 'game/stored', tabs }).problems[0]).toMatch(/^screen: .*"game\/live"/);
    expect(read({ version: 2, tabs }).problems[0]).toMatch(/^version: .*reads version 1/);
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

  it('has limits', () => {
    let deep: unknown = A;
    for (let i = 0; i < 30; i++) {
      deep = { split: i % 2 === 0 ? 'row' : 'column', parts: [half(deep), half(A)] };
    }
    expect(paneOf(deep).problems[0]).toMatch(/too many rows/);
    expect(paneOf(row(...Array.from({ length: 101 }, () => half(A)))).problems[0]).toMatch(
      /101 charts/,
    );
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
