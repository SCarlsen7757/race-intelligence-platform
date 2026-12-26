/**
 * An address below the place this app is at, such as `/raceroom/` on a server that has more than one.
 *
 * For what goes round the router, which knows it already.
 *
 * @param path Without a slash in front.
 */
export const here = (path: string) => import.meta.env.BASE_URL + path;
