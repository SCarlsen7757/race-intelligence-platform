import type { SimLaps, TraceSet } from './simLaps';

/** What to see of the laps: a set of rows, or one kind by itself. */
export function SetPicker({
  laps: { sets, singles },
  set,
  onSet,
}: {
  laps: SimLaps;
  set: TraceSet;
  /** Without an id it is the first. */
  onSet: (id: string | undefined) => void;
}) {
  const options = (all: readonly TraceSet[]) =>
    all.map(({ id, name }) => (
      <option key={id} value={id}>
        {name}
      </option>
    ));

  return (
    <label className="lap-picker__set">
      <span>Traces</span>
      <select
        value={set.id}
        onChange={({ target }) => onSet(target.value === sets[0]!.id ? undefined : target.value)}
      >
        <optgroup label="Sets">{options(sets)}</optgroup>
        <optgroup label="One by one">{options(singles)}</optgroup>
      </select>
    </label>
  );
}
