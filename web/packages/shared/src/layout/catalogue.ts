import type { ComponentType } from 'react';

export interface Size {
  readonly width: number;
  readonly height: number;
}

/** Something to look at. A screen is made of these, and `Session` is what they are about. */
export interface Chart<Session> {
  /** Layouts are saved with it, so it never changes. */
  readonly id: string;
  readonly name: string;
  /** Where it is in the list of charts. */
  readonly subject: string;
  /** What it shows, in a sentence. */
  readonly about: string;
  /** What is in it, for the guide. The chart itself has no explanations. */
  readonly Terms?: ComponentType;
  /** It cannot be read in any less, in pixels. It is given more, and has to fill it. */
  readonly least: Size;
  /** Why there is nothing to show just now. It is only drawn when there is no reason. */
  readonly missing?: (session: Session) => string | null;
  readonly Component: ComponentType;
}

/** A chart as it is for the session on screen. */
export interface ShownChart {
  readonly id: string;
  readonly name: string;
  readonly subject: string;
  readonly about: string;
  readonly least: Size;
  /** Null when there is something to show. */
  readonly missing: string | null;
  readonly Component: ComponentType;
}

export type ShownCharts = ReadonlyMap<string, ShownChart>;

export function chartsFor<Session>(
  charts: readonly Chart<Session>[],
  session: Session,
): ShownCharts {
  return new Map(
    charts.map((chart) => [chart.id, { ...chart, missing: chart.missing?.(session) ?? null }]),
  );
}
