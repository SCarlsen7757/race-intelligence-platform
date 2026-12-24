import type { ReactNode } from 'react';

/** Words and marks from the screens, each with what it means. */
export function Terms({ children }: { children: ReactNode }) {
  return <dl>{children}</dl>;
}

export function Term({
  name,
  label,
  unit,
  children,
}: {
  name: ReactNode;
  /** In words, when the name is a picture. */
  label?: string;
  unit?: string;
  children: ReactNode;
}) {
  return (
    <div>
      <dt>
        {name}
        {label !== undefined && <span className="visually-hidden">{label}</span>}
        {unit !== undefined && unit !== '' && <small> {unit}</small>}
      </dt>
      <dd>{children}</dd>
    </div>
  );
}
