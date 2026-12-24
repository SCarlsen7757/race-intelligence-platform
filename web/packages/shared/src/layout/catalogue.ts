import type { ComponentType } from 'react';

/** Something to look at. A screen is made of these, and `Session` is what they are about. */
export interface Chart<Session> {
  /** Layouts are saved with it, so it never changes. */
  readonly id: string;
  readonly name: string;
  /** What it shows, in a sentence. */
  readonly about: string;
  /** What is in it, for the guide. The chart itself has no explanations. */
  readonly Terms?: ComponentType;
  /** Why there is nothing to show just now. It is only drawn when there is no reason. */
  readonly missing?: (session: Session) => string | null;
  readonly Component: ComponentType;
}
