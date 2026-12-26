import type { LapLine, LapLines } from './drawLapLines';

/** What the chart shows of the driver and the nearest cars, for somebody who cannot see it. */
export function lapLinesInWords({ lines, label, words = label, crowd = false }: LapLines): string {
  const isShown = ({ points, chosen, near }: LapLine) =>
    (!crowd || chosen || near === true) &&
    // Not the one that the others are measured from.
    points.some(({ value }) => value !== 0);
  const at = ({ lap, value }: LapLine['points'][number]) =>
    `${words(value)} ${lap === 0 ? 'at the start' : `on lap ${lap}`}`;

  return lines
    .filter(isShown)
    .map(
      ({ name, points }) =>
        `${name}: ${[...new Set([points[0]!, points.at(-1)!])].map(at).join(', ')}.`,
    )
    .join(' ');
}
