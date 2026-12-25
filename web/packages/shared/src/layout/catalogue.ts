import type { ComponentType } from 'react';
import type { ChartPart } from './parts';

export interface Size {
  readonly width: number;
  readonly height: number;
}

/** What every chart is given. */
export interface ChartProps {
  /** The parts to show, in this order. */
  readonly show: readonly string[];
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
  /** What is in it that a person can choose from. Without any, there is nothing to choose. */
  readonly parts?: readonly ChartPart[];
  /** The parts that are shown when nobody has chosen any. All of them when this is absent. */
  readonly usual?: (session: Session) => readonly string[];
  /** The least room with these parts. The same as always when this is absent. */
  readonly leastWith?: (show: readonly string[]) => Size;
  /** A hook with the parts that there is nothing to show for just now, and why. */
  readonly useAbsent?: () => ReadonlyMap<string, string>;
  /** Why there is nothing to show just now. It is only drawn when there is no reason. */
  readonly missing?: (session: Session) => string | null;
  readonly Component: ComponentType<ChartProps>;
}

/** A chart as it is for the session on screen. */
export interface ShownChart extends Pick<
  Chart<never>,
  'id' | 'name' | 'subject' | 'about' | 'least' | 'leastWith' | 'Component'
> {
  readonly parts: readonly ChartPart[];
  readonly usual: readonly string[];
  readonly useAbsent: () => ReadonlyMap<string, string>;
  /** Null when there is something to show. */
  readonly missing: string | null;
}

export type ShownCharts = ReadonlyMap<string, ShownChart>;

const NOTHING: ReadonlyMap<string, string> = new Map();
const useNothing = () => NOTHING;

export function chartsFor<Session>(
  charts: readonly Chart<Session>[],
  session: Session,
): ShownCharts {
  return new Map(
    charts.map((chart) => {
      const { parts = [], useAbsent = useNothing } = chart;
      return [
        chart.id,
        {
          ...chart,
          parts,
          useAbsent,
          usual: chart.usual?.(session) ?? parts.map(({ id }) => id),
          missing: chart.missing?.(session) ?? null,
        },
      ];
    }),
  );
}
