/**
 * The colours every chart shares, as values because a canvas cannot read a CSS custom property.
 *
 * What a colour *means* belongs to the app: which hue is throttle and which is RPM is not here.
 */
export const CHART_COLOURS = {
  // `colours.test.ts` holds these two to the stylesheet's `--text-muted` and `--bg-hover`.
  axis: '#8b93a7',
  track: '#1e1e24',

  grid: '#1f1f25',

  /** A single line with nothing beside it to be told apart from. */
  line: '#5aa9ff',

  // A target range drawn behind the lines, and its best value. The quietest things on the plot: the
  // band qualifies a reading and must not compete with it.
  window: 'rgba(61, 220, 132, 0.10)',
  windowEdge: 'rgba(61, 220, 132, 0.45)',
} as const;

/**
 * Colours for lines that are the same measurement of different things, such as four wheels or
 * several cars. Neighbours are far apart in hue rather than only in lightness, because one line
 * leaving the others is what such a chart is read for.
 */
export const SERIES_COLOURS = ['#6fa8ff', '#ffb454', '#4fd1c5', '#f472b6'] as const;
