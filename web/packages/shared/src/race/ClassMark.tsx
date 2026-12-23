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

export function ClassMark({ index }: { index: number }) {
  return (
    <svg className="class-mark" viewBox="-7 -7 14 14" aria-hidden="true">
      <ClassShape index={index} size={5} />
    </svg>
  );
}
