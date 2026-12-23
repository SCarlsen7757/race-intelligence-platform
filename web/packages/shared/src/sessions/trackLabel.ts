/** Names a layout once. RaceRoom's "Brands Hatch Grand Prix" already ends with its layout's name. */
export function trackLabel(trackName?: string | null, layoutName?: string | null): string {
  if (trackName === undefined || trackName === null || trackName === '') {
    return 'Unknown track';
  }

  return layoutName === undefined ||
    layoutName === null ||
    layoutName === '' ||
    trackName.endsWith(layoutName)
    ? trackName
    : `${trackName}, ${layoutName}`;
}
