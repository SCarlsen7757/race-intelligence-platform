import type { ReactNode } from 'react';

/** A time that is the best of its kind when `when` says so. The colour alone would not be read out. */
export const Best = ({ when, children }: { when: boolean; children: ReactNode }) =>
  when ? (
    <span className="best">
      {children}
      <span className="visually-hidden"> best</span>
    </span>
  ) : (
    children
  );
