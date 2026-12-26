import { useSimBase } from '../sim/sim';
import { forget, useLoaded } from '../ui/useLoaded';

/** Classes beyond these look the same as each other, which is better than a class that looks like another. */
const SHAPES = ['circle', 'square', 'diamond', 'triangle'] as const;

/** The colour's name for a class. Without classes the marks have no colour. */
export const classColour = (index: number | undefined): string =>
  index === undefined
    ? 'var(--ink)'
    : index < SHAPES.length
      ? `var(--class-${index + 1})`
      : 'var(--muted)';

/** The shape of a class, about as large to the eye in each of them. */
function ClassShape({
  index,
  x = 0,
  y = 0,
  size,
}: {
  index: number | undefined;
  x?: number;
  y?: number;
  size: number;
}) {
  const fill = classColour(index);
  switch (SHAPES[index ?? 0]) {
    case 'circle':
      return <circle cx={x} cy={y} r={size} fill={fill} />;
    case 'square':
      return (
        <rect
          x={x - size * 0.88}
          y={y - size * 0.88}
          width={size * 1.76}
          height={size * 1.76}
          fill={fill}
        />
      );
    case 'triangle':
      return (
        <path
          d={`M${x} ${y - size * 1.2}L${x + size * 1.15} ${y + size * 0.85}H${x - size * 1.15}Z`}
          fill={fill}
        />
      );
    default:
      return (
        <path
          d={`M${x} ${y - size * 1.25}L${x + size * 1.25} ${y}L${x} ${y + size * 1.25}L${x - size * 1.25} ${y}Z`}
          fill={fill}
        />
      );
  }
}

interface ClassSymbolProps {
  /** The game's own id of the class. */
  id: string | null | undefined;
  /** Undefined when all cars are in the same one, and then it is not said which. */
  index: number | undefined;
  x?: number;
  y?: number;
  size: number;
  /** A logo has more in it than a shape, so it is larger. */
  logoSize: number;
}

/** The logo of a class in a ring of its colour. Until it is there, or when there is none, a shape in that colour. */
export function ClassSymbol({ id, index, x = 0, y = 0, size, logoSize }: ClassSymbolProps) {
  const { pictures } = useSimBase();
  const logo = id == null || index === undefined ? null : pictures.carClass(id);
  const isLoaded = useLoaded(logo);
  if (logo === null || !isLoaded) {
    return <ClassShape index={index} x={x} y={y} size={size} />;
  }

  const inner = logoSize * 0.86;
  return (
    <>
      <circle cx={x} cy={y} r={logoSize} fill={classColour(index)} />
      <image
        href={logo}
        x={x - inner}
        y={y - inner}
        width={inner * 2}
        height={inner * 2}
        onError={() => forget(logo)}
      />
    </>
  );
}

/** In a line of text. Its name is said when the mouse is on it, and by a screen reader. */
export function ClassMark({ index, id = null }: { index: number; id?: string | null | undefined }) {
  const name = useSimBase().carClassName(id ?? '');

  return (
    <svg
      className="class-mark"
      viewBox="-8.75 -8.75 17.5 17.5"
      {...(name === undefined ? { 'aria-hidden': true } : { role: 'img', 'aria-label': name })}
    >
      {name !== undefined && <title>{name}</title>}
      <ClassSymbol id={id} index={index} size={5} logoSize={8.75} />
    </svg>
  );
}
