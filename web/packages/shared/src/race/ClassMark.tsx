import { useSimBase } from '../sim/sim';
import { classLabel } from './classes';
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
export function ClassShape({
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

/** How large they are in a line of text. A logo has more in it than a shape, so it is larger. */
const SHAPE = 5;
const LOGO = 8.75;
const BOX = `${-LOGO} ${-LOGO} ${2 * LOGO} ${2 * LOGO}`;

/** The address of the logo of a class once it is there to be drawn, and null until then. */
function useLogo(id: string | null): string | null {
  const { pictures } = useSimBase();
  const logo = id === null ? null : pictures.carClass(id);

  return useLoaded(logo) ? logo : null;
}

/** A logo in a ring of the colour of its class. */
function RingedLogo({ src, index }: { src: string; index: number }) {
  const inner = LOGO * 0.86;
  return (
    <>
      <circle r={LOGO} fill={classColour(index)} />
      <image
        href={src}
        x={-inner}
        y={-inner}
        width={inner * 2}
        height={inner * 2}
        onError={() => forget(src)}
      />
    </>
  );
}

/**
 * The class of a car in a line of text: its logo, or until that is there, a shape. Its name is said when the mouse is
 * on it, and by a screen reader.
 */
export function ClassMark({ index, id = null }: { index: number; id?: string | null | undefined }) {
  const name = classLabel(useSimBase(), id);
  const logo = useLogo(id);

  return (
    <svg
      className="class-mark"
      viewBox={BOX}
      {...(name === undefined ? { 'aria-hidden': true } : { role: 'img', 'aria-label': name })}
    >
      {name !== undefined && <title>{name}</title>}
      <circle className="class-mark__ground" r={LOGO * 1.12} />
      {logo === null ? (
        <ClassShape index={index} size={SHAPE} />
      ) : (
        <RingedLogo src={logo} index={index} />
      )}
    </svg>
  );
}

/** What the shapes and the logos of a session mean, for the line with the tabs. Classes that count as one are one of them. */
export function ClassList({ classes }: { classes: ReadonlyMap<string, number> }) {
  const { carClassName, carClassGroup } = useSimBase();
  if (classes.size === 0) {
    return null;
  }

  return (
    <ul className="class-list" aria-label="Classes">
      {[...Map.groupBy(classes.keys(), (id) => classes.get(id)!)].map(([index, ids]) => {
        const name = carClassGroup(ids[0]!)?.name ?? carClassName(ids[0]!) ?? `Class ${ids[0]!}`;
        return (
          <li key={index}>
            <svg className="class-list__mark" viewBox={BOX} aria-hidden="true">
              <ClassShape index={index} size={SHAPE} />
            </svg>
            {ids.map((id) => (
              <ListedLogo key={id} id={id} index={index} beside={name} />
            ))}
            {name}
          </li>
        );
      })}
    </ul>
  );
}

/**
 * Empty until the logo is there, because the shape is beside it already. It says its own name when that is not the one
 * beside it: some logos differ only in a small year.
 */
function ListedLogo({ id, index, beside }: { id: string; index: number; beside: string }) {
  const logo = useLogo(id);
  const name = useSimBase().carClassName(id);
  const says =
    name === undefined || name === beside
      ? { 'aria-hidden': true }
      : { role: 'img', 'aria-label': name, title: name };

  return (
    <span className="class-list__mark" {...says}>
      {logo !== null && (
        <svg viewBox={BOX} aria-hidden="true">
          <RingedLogo src={logo} index={index} />
        </svg>
      )}
    </span>
  );
}
