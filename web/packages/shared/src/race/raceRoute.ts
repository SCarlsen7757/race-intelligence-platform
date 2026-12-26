import { parseTabSearch, type TabSearch } from '../layout/useLayout';

/** What the address says is on screen. */
export interface RaceSearch extends TabSearch {
  /** In a replay, the number of the driver to begin with. */
  readonly driver?: number;
}

/** The route of one live session, for an app to put in its tree with `roomId` in the path and `RaceView` on it. */
export const RACE_ROUTE = {
  validateSearch: (search: Record<string, unknown>): RaceSearch => ({
    ...parseTabSearch(search),
    ...(Number.isInteger(search.driver) ? { driver: search.driver as number } : {}),
  }),
};
