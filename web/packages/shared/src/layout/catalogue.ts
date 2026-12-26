import type { ComponentType } from 'react';
import { pageOf, type GuideTerm, type Screen } from '../guide/page';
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
  /** How to read it, for the guide. The chart itself has no explanations. */
  readonly terms?: readonly GuideTerm[];
  /** One to look at in the guide. */
  readonly Example?: ComponentType;
  /** What there has to be for it to show anything, for the guide. The same as {@link missing} says. */
  readonly needs?: string;
  /** The page of the guide that explains it, when that is not one of its own. */
  readonly guide?: string;
  /** Pages of the guide to go on with. */
  readonly see?: readonly string[];
  /** It cannot be read in any less, in pixels. It is given more, and has to fill it. */
  readonly least: Size;
  /** What is in it that a person can choose from. Without any, there is nothing to choose. */
  readonly parts?: readonly ChartPart[];
  /**
   * The parts that are shown when nobody has chosen any, always the same or by the session. All of
   * them when this is absent.
   */
  readonly usual?: readonly string[] | ((session: Session) => readonly string[]);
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
  /** Its page of the guide. */
  readonly guide: string;
  readonly parts: readonly ChartPart[];
  readonly usual: readonly string[];
  readonly useAbsent: () => ReadonlyMap<string, string>;
  /** Null when there is something to show. */
  readonly missing: string | null;
  /** Tries to get what is missing once more, when that can help. */
  readonly retry?: () => void;
}

export type ShownCharts = ReadonlyMap<string, ShownChart>;

const NOTHING: ReadonlyMap<string, string> = new Map();
const useNothing = () => NOTHING;

/** Why the charts have nothing to be about yet. */
export interface Without {
  readonly reason: string;
  readonly retry?: () => void;
}

/** `without` is for all of them, and comes before what each says itself. */
export function chartsFor<Session>(
  charts: readonly Chart<Session>[],
  session: Session | null,
  screen: Screen,
  without: Without | null = null,
): ShownCharts {
  return new Map(
    charts.map((chart) => {
      const { parts = [], usual = parts.map(({ id }) => id), useAbsent = useNothing } = chart;
      return [
        chart.id,
        {
          ...chart,
          guide: pageOf(screen, chart),
          parts,
          useAbsent,
          usual:
            typeof usual !== 'function'
              ? usual
              : session === null
                ? parts.map(({ id }) => id)
                : usual(session),
          missing:
            without?.reason ?? (session === null ? null : (chart.missing?.(session) ?? null)),
          ...(without?.retry && { retry: without.retry }),
        },
      ];
    }),
  );
}
