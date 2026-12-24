import { Children, type CSSProperties, type ReactNode } from 'react';

/** About how many letters wide it is. A unit is smaller than the number. */
const lengthOf = (children: ReactNode) =>
  Children.toArray(children).reduce<number>(
    (sum, part) =>
      sum + (typeof part === 'string' || typeof part === 'number' ? String(part).length : 2),
    0,
  );

/** One key number: what it is, the number, and what it depends on. */
export function Figure({
  name,
  children,
  detail,
}: {
  name: string;
  children: ReactNode;
  detail?: ReactNode;
}) {
  return (
    <div className="figure" style={{ '--length': lengthOf(children) } as CSSProperties}>
      <dt>{name}</dt>
      <dd>
        <b>{children}</b>
        <small>{detail}</small>
      </dd>
    </div>
  );
}
