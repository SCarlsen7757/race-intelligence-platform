import type { OperatingWindow, OperatingWindowRow } from './contracts';

/**
 * The tyre band for one corner, in the shape a chart draws it in.
 *
 * The wire sends one row per corner and compound; a chart has a corner and wants the bounds. A
 * missing row is an empty window rather than an invented one — a band built from a nominal value
 * tells an engineer their tyres are cold with the same confidence the simulator would have used to
 * tell them the truth.
 */
export function tyreWindow(
  windows: readonly OperatingWindowRow[] | undefined,
  corner: number,
): OperatingWindow {
  const row = windows?.find((candidate) => candidate.corner === corner);
  return {
    optimal: row?.tyreOptimalCelsius ?? null,
    cold: row?.tyreColdCelsius ?? null,
    hot: row?.tyreHotCelsius ?? null,
  };
}

/** The brake band for one corner. See {@link tyreWindow}; a brake has one reading, not three. */
export function brakeWindow(
  windows: readonly OperatingWindowRow[] | undefined,
  corner: number,
): OperatingWindow {
  const row = windows?.find((candidate) => candidate.corner === corner);
  return {
    optimal: row?.brakeOptimalCelsius ?? null,
    cold: row?.brakeColdCelsius ?? null,
    hot: row?.brakeHotCelsius ?? null,
  };
}
