/**
 * Writes `app/telemetry/channels.gen.ts` from the channel manifest.
 *
 * The manifest is the single declaration of what a RaceRoom sample holds. The C# side is generated
 * from it by a Roslyn source generator; this is the same thing for TypeScript. The result is
 * committed, so a type check or an image build does not need the manifest, and CI fails when it is
 * out of date.
 *
 *   npm run channels
 */
import { readFileSync, writeFileSync } from 'node:fs';

const manifest = new URL('../../../../channels/raceroom-telemetry.channels', import.meta.url);
const output = new URL('../app/telemetry/channels.gen.ts', import.meta.url);

const CORNERS = ['Fl', 'Fr', 'Rl', 'Rr'];
const TREAD = ['Inner', 'Middle', 'Outer'];

/** How each C# type arrives in JSON. */
const TYPES = {
  Guid: 'string',
  DateTimeOffset: 'string',
  bool: 'boolean',
  short: 'number',
  int: 'number',
  long: 'number',
  float: 'number',
  double: 'number',
};

const NAMES = {
  one: (name) => [name],
  wheels: (name) => CORNERS.map((corner) => name + corner),
  tread: (name) => CORNERS.flatMap((corner) => TREAD.map((part) => name + corner + part)),
};

const lines = [];

readFileSync(manifest, 'utf8')
  .split(/\r?\n/)
  .forEach((text, index) => {
    const [kind, name, , clrType] = text.replace(/#.*/, '').trim().split(/\s+/);

    if (kind === '') {
      return;
    }

    if (kind === 'group') {
      lines.push('', `  // ${name}`);
      return;
    }

    const type = TYPES[clrType?.replace('?', '')];
    if (NAMES[kind] === undefined || type === undefined) {
      throw new Error(`Line ${index + 1} of the channel manifest is not understood: ${text}`);
    }

    lines.push(...NAMES[kind](name).map((channel) => `  ${channel}?: ${type};`));
  });

writeFileSync(
  output,
  `// Generated from channels/raceroom-telemetry.channels by \`npm run channels\`. Do not edit.

/**
 * One RaceRoom sample.
 *
 * Every channel is optional, because a value the simulator did not report is left out rather than
 * sent as a zero.
 */
export interface RaceRoomSample {
${lines.slice(1).join('\n')}
}
`,
);
