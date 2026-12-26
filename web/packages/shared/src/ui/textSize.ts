/** How many times the usual size the reader has chosen for text, as `--text` in the stylesheets. */
export const textSize = (): number =>
  Math.max(1, parseFloat(getComputedStyle(document.documentElement).fontSize) / 16 || 1);

/** As in the stylesheets. There nothing is beside anything else. */
export const isPhone = (): boolean => matchMedia('(width < 47.5em)').matches;
