import type { ComponentType, ReactNode } from 'react';

/** Something on the screens, and what it means. */
export interface GuideTerm {
  readonly name: string;
  /** How it looks on the screens. Then the name is only said by a screen reader. */
  readonly mark?: ReactNode;
  readonly unit?: string;
  readonly about: string;
  /** The page with more about it. */
  readonly page?: string;
}

export interface GuideSection {
  readonly heading?: string;
  readonly text?: string;
  readonly Picture?: ComponentType;
  readonly terms?: readonly GuideTerm[];
}

/** One subject. All of it is data, so that it can be searched, and so that a test can follow every link. */
export interface GuidePage {
  /** It is in the address. */
  readonly id: string;
  readonly title: string;
  /** What it stands under in the list of pages. */
  readonly group: string;
  /** What it is about, in a sentence. */
  readonly about: string;
  readonly sections: readonly GuideSection[];
  /** Other pages. */
  readonly see?: readonly string[];
}

/** A chart in a live session and one in a stored session can have the same id and not be the same. */
export type Screen = 'live' | 'stored';

/** The page about a chart. A chart that is one row or number of another one leads to that one's. */
export const pageOf = (
  screen: Screen,
  { id, guide }: { readonly id: string; readonly guide?: string | undefined },
): string => guide ?? `${screen}-${id}`;
