/** The nearest round number that is no less: 1, 2 or 5 with zeros. */
export function roundStep(step: number): number {
  const size = 10 ** Math.floor(Math.log10(step));
  return [1, 2, 5, 10].map((times) => times * size).find((option) => option >= step * 0.999)!;
}

/** Round numbers to put on an axis: at least `step` apart, from one end to the other. */
export function ticks(low: number, high: number, step: number): readonly number[] {
  const round = roundStep(step);
  const first = Math.ceil(low / round - 1e-6);
  const last = Math.floor(high / round + 1e-6);

  return Array.from({ length: Math.max(0, last - first + 1) }, (_, i) =>
    Number(((first + i) * round).toPrecision(12)),
  );
}

/** The same, but closer together where there would be only one: a single number is no scale. */
export function scaleTicks(low: number, high: number, step: number): readonly number[] {
  const found = ticks(low, high, step);

  return found.length > 1 || !(high > low) ? found : scaleTicks(low, high, step / 2);
}

/** The lowest and highest value, over one or more series. Null when there are none. */
export function extent(
  series: readonly ArrayLike<number>[],
  from: number,
  to: number,
): readonly [number, number] | null {
  let low = Infinity;
  let high = -Infinity;
  for (const values of series) {
    for (let i = from; i <= to; i++) {
      if (values[i]! < low) {
        low = values[i]!;
      }
      if (values[i]! > high) {
        high = values[i]!;
      }
    }
  }

  return low > high ? null : [low, high];
}
