import type { ReactNode } from 'react';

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
    <div className="figure">
      <dt>{name}</dt>
      <dd>
        <b>{children}</b>
        <small>{detail}</small>
      </dd>
    </div>
  );
}
