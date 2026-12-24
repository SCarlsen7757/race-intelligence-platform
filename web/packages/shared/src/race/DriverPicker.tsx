import type { TowerRow } from '../live/contracts';

type Row = Pick<TowerRow, 'driverKey' | 'displayName' | 'tier'>;

/** Whose car the charts are about, for tabs without the timing. */
export function DriverPicker({
  rows,
  selected,
  onSelect,
}: {
  rows: readonly Row[];
  selected: string;
  onSelect: (driverKey: string) => void;
}) {
  const own = rows.filter(({ tier }) => tier === 'Self');
  const others = rows.filter(({ tier }) => tier !== 'Self');
  const options = (group: readonly Row[]) =>
    group.map(({ driverKey, displayName }) => (
      <option key={driverKey} value={driverKey}>
        {displayName}
      </option>
    ));

  return (
    <label className="driver-picker">
      <span>Driver</span>
      <select value={selected} onChange={(event) => onSelect(event.target.value)}>
        {!rows.some(({ driverKey }) => driverKey === selected) && (
          <option value={selected}>No longer here</option>
        )}
        {own.length > 0 && <optgroup label="With telemetry">{options(own)}</optgroup>}
        {others.length > 0 && <optgroup label="Timing only">{options(others)}</optgroup>}
      </select>
    </label>
  );
}
