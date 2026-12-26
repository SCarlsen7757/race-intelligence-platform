import type { Pane } from './pane';
import type { ChartPart } from './parts';
import type { KnownChart, LayoutPlace, LayoutTab } from './readLayout';
import { LAYOUT_VERSION } from './TabStore';

/** The file with some tabs in it, which is also what an AI is asked to write. */
export const layoutText = (screen: string, tabs: readonly LayoutTab[]): string =>
  JSON.stringify(
    { version: LAYOUT_VERSION, screen, tabs: tabs.map(({ name, pane }) => ({ name, pane })) },
    (key, value: unknown) =>
      // Three digits that count, so that not even a very small one becomes nothing.
      key === 'size' && typeof value === 'number' ? Number(value.toPrecision(3)) : value,
    2,
  );

const block = (json: string) => `\`\`\`json\n${json}\n\`\`\``;

/**
 * Everything an AI has to know to make a layout, to be pasted into a chat.
 *
 * It goes to somebody else's service, so nothing about the session, the drivers or the server is in it.
 */
export function textForAi({ screen, charts, room }: LayoutPlace, now: LayoutTab | null): string {
  const subjects = [...new Set(charts.map(({ subject }) => subject))];
  const [first, second, third] = exampleOf(charts);
  const example: Pane = {
    split: 'row',
    parts: [
      { size: 1, pane: first! },
      {
        size: 2,
        pane: {
          split: 'column',
          parts: [
            { size: 3, pane: second! },
            { size: 1, pane: third! },
          ],
        },
      },
    ],
  };

  return `You help me arrange the charts on my dashboard for sim racing. I tell you what I want to see, and you answer with a layout as JSON. I paste your answer into the dashboard, which reads the JSON and shows it.

# How to answer

- If I have not said what I want to see, ask me first.
- Give one JSON object in a code block, and always the whole of it, also after a small change.
- Use only the charts and the parts that are listed here, by their id. If something I want is not there, say so.
- If the dashboard finds a mistake I send you what it says. Then correct it.
- What you make becomes a new tab, or takes the place of the one I have now. My other tabs stay as they are, so leave them out.

# The format

${block(layoutText(screen, [{ name: 'Example', pane: example }]))}

- \`version\` and \`screen\` are always as they are here.
- \`tabs\` has one tab, unless I ask for several. Give each a short name.
- A \`pane\` is one chart, or a \`split\` with two or more \`parts\`. Each part has a \`size\` and a \`pane\`, which can be split again.
- \`"row"\` puts its parts beside each other, from left to right. \`"column"\` puts them above each other, from top to bottom.
- \`size\` is the share of the room, compared with the other parts of the same split. It can be any number above 0.
- \`show\` chooses what is in a chart, in that order. It is a list of the ids of its parts. Without it, the chart shows what is usual, which can be fewer than all of them, and leaves out what matters least when it is small. Use it when I want to see only some things, or something in another order. To leave one thing out, list all the others.
- A part that is always there does not have to be in the list. One that cannot be moved has a place of its own, wherever it is in the list.
- The same chart can be there more than once, with something else in each.

# The room

The charts have ${Math.floor(room.width)} x ${Math.floor(room.height)} pixels together. Each chart below has the least size it can be read in. In a row the least widths are added, and in a column the least heights. The sum has to be within the room, or I have to scroll. Charts fill what they are given, so what matters most gets the most. In a larger or smaller window the shares stay the same.

# The charts

${subjects
  .map(
    (subject) =>
      `## ${subject}\n\n${charts
        .filter((chart) => chart.subject === subject)
        .map(describe)
        .join('\n')}`,
  )
  .join('\n\n')}
${
  now === null
    ? ''
    : `
# The tab I have now

${block(layoutText(screen, [now]))}
`
}`;
}

/** Two charts of which one has parts to choose, and one that is there twice when there are not enough. */
function exampleOf(charts: readonly KnownChart[]): readonly Pane[] {
  const chosen = charts.find(({ parts = [] }) => parts.length > 2) ?? charts[0]!;
  const others = charts.filter((chart) => chart !== chosen);
  const { id, parts = [] } = chosen;

  return [
    { chart: others[0]?.id ?? id },
    { chart: others[1]?.id ?? id },
    parts.length > 2 ? { chart: id, show: [parts[1]!.id, parts[0]!.id] } : { chart: id },
  ];
}

function notesOn({ always, fixed }: ChartPart): string {
  const notes = [always === true && 'always there', fixed === true && 'cannot be moved'];
  const said = notes.filter((note) => note !== false);
  return said.length === 0 ? '' : ` (${said.join(', ')})`;
}

function describe({
  id,
  name,
  about,
  needs,
  least,
  leastWith,
  parts = [],
  usual,
}: KnownChart): string {
  const all = leastWith?.(parts.map((part) => part.id));
  const sizes = `At least ${least.width} x ${least.height}${
    all === undefined || (all.width === least.width && all.height === least.height)
      ? ''
      : `, and ${all.width} x ${all.height} with all its parts chosen`
  }.`;
  const lines = parts.map(
    (part) => `  - \`${part.id}\` ${part.name}${notesOn(part)}: ${part.about}`,
  );

  return [
    `- \`${id}\` ${name}. ${about} ${sizes}${needs === undefined ? '' : ` Needs: ${needs}`}`,
    ...(parts.length === 0
      ? []
      : [
          `  Its parts${
            usual === undefined
              ? ''
              : typeof usual === 'function'
                ? '. Which are usual depends on the kind of session'
                : `. Usual are ${usual.map((part) => `\`${part}\``).join(', ')}`
          }:`,
        ]),
    ...lines,
  ].join('\n');
}

/** What to send back to whoever made a layout that cannot be used. */
export const problemsText = (problems: readonly string[]): string =>
  `The dashboard cannot use this layout:\n\n${problems.map((problem) => `- ${problem}`).join('\n')}\n\nCorrect it, and give me the whole JSON again.`;

/** A file name that every system can have. */
export const fileName = (screen: string, name: string): string =>
  `${`layout ${screen} ${name}`
    .toLowerCase()
    .replace(/[^\p{L}\p{N}]+/gu, '-')
    .replace(/^-|-$/g, '')}.json`;
