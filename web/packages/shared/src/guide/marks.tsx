import { ClassMark } from '../race/ClassMark';
import { ComputerMark } from '../race/ComputerMark';
import type { GuideTerm } from './page';

/* What several charts have in common, so that it is explained with the same words everywhere. */

export const TELEMETRY: GuideTerm = {
  name: 'Bold name',
  mark: <b>Bold name</b>,
  about: 'The driver sends telemetry, so there are pedals, fuel, tyres and more.',
};

export const COMPUTER: GuideTerm = {
  name: 'AI',
  mark: <ComputerMark />,
  about: 'The game drives the car, and not a player.',
};

export const CLASSES: GuideTerm = {
  name: 'Coloured shapes, or logos in a ring',
  mark: (
    <>
      <ClassMark index={0} />
      <ClassMark index={1} />
      <ClassMark index={2} />
      <ClassMark index={3} />
    </>
  ),
  about:
    'The class of the car. The list by the tabs has the shape, the logo and the name of each. Classes that count as one have the same shape, and logos of their own. The circle has the shapes. The tables have the logos, or the shape when there is none. Not there when all cars are in the same one.',
};

export const NOT_VALID: GuideTerm = {
  name: 'Struck through',
  mark: <s>1:16.138</s>,
  about: 'The lap did not count.',
};

export const BEST: GuideTerm = {
  name: 'Purple time',
  mark: <span className="best">1:30.000</span>,
  about: 'Nobody has a better one.',
};

export const LOST: GuideTerm = {
  name: 'Yellow, with a plus',
  mark: <span className="lost">+0.123</span>,
  about: 'Seconds lost to the lap it is compared with.',
};

export const WON: GuideTerm = {
  name: 'Blue, with a minus',
  mark: <span className="won">{'\u2212'}0.123</span>,
  about: 'Seconds won.',
};

export const solid = (about: string): GuideTerm => ({
  name: 'Solid line',
  mark: <span className="lap-picker__line" />,
  about,
});

export const dashed = (about: string): GuideTerm => ({
  name: 'Dashed line',
  mark: <span className="lap-picker__line lap-picker__line--reference" />,
  about,
});

export const WHEELS: GuideTerm = {
  name: 'FL, FR, RL, RR',
  about:
    'Front left, front right, rear left and rear right. They are placed as on the car, and have the same scale.',
};

const Flag = ({ flag, children }: { flag: 'yellow' | 'green'; children: string }) => (
  <span className="guide__flag" data-flag={flag}>
    {children}
  </span>
);

export const YELLOW: GuideTerm = {
  name: 'Yellow S2',
  mark: <Flag flag="yellow">Yellow S2</Flag>,
  about: 'Sector 2 is under yellow.',
};

export const GREEN: GuideTerm = {
  name: 'Green S2',
  mark: <Flag flag="green">Green S2</Flag>,
  about: 'Sector 2 has cleared. It is shown for three seconds.',
};

/** From, to and how strong, in percent of the lap. */
const STRIP = [
  ['lost', 12, 22, 1],
  ['lost', 22, 30, 0.4],
  ['won', 55, 62, 0.5],
  ['won', 62, 68, 1],
] as const;

/** What one lap looks like in the list. */
export const Strip = () => (
  <svg className="guide__strip" viewBox="0 0 100 10" preserveAspectRatio="none">
    {STRIP.map(([kind, from, to, strength]) => (
      <rect
        key={from}
        className={kind}
        x={from}
        width={to - from}
        y={kind === 'won' ? 5 : 0}
        height={kind === 'won' ? 5 : 10}
        fill="currentColor"
        fillOpacity={strength}
      />
    ))}
  </svg>
);

/** A label of the Circle of Doom, drawn by the same rules as there. */
export const CircleLabel = ({
  text,
  kind,
}: {
  text: string;
  kind: 'chosen' | 'telemetry' | 'other' | 'plain-telemetry' | 'plain' | 'rejoin' | 'near';
}) => (
  <svg className="doom__circle guide__label" viewBox="-24 -14 48 28">
    <g
      className="doom__label"
      style={{ color: 'var(--class-1)' }}
      data-plain={kind.startsWith('plain')}
      data-near={kind === 'near'}
      {...(kind === 'rejoin'
        ? { 'data-rejoin': true }
        : { 'data-car': '', 'data-telemetry': kind.endsWith('telemetry') })}
      aria-selected={kind === 'chosen'}
    >
      <rect x={-22} y={-12} width={44} height={24} />
      <text className="doom__alone" y={5}>
        {text}
      </text>
    </g>
  </svg>
);
