import { useId } from 'react';
import type { TowerRow } from '../live/contracts';

type Row = Pick<TowerRow, 'driverKey' | 'displayName' | 'tier'>;

/** Whose car the charts are about, for tabs without the timing. */
export function DriverPicker({
  rows,
  selected,
  onSelect,
  missing = 'No longer here',
}: {
  rows: readonly Row[];
  selected: string;
  onSelect: (driverKey: string) => void;
  /** Instead of the name of somebody who is not in the rows. */
  missing?: string;
}) {
  const id = useId();
  const own = rows.filter(({ tier }) => tier === 'Self');
  const others = rows.filter(({ tier }) => tier !== 'Self');
  const options = (group: readonly Row[]) =>
    group.map(({ driverKey, displayName }) => (
      <option key={driverKey} value={driverKey}>
        {displayName}
      </option>
    ));

  return (
    <div className="driver-picker">
      <label htmlFor={id}>Driver</label>
      <select id={id} value={selected} onChange={(event) => onSelect(event.target.value)}>
        {!rows.some(({ driverKey }) => driverKey === selected) && (
          <option value={selected}>{missing}</option>
        )}
        {own.length > 0 && <optgroup label="With telemetry">{options(own)}</optgroup>}
        {others.length > 0 && <optgroup label="Timing only">{options(others)}</optgroup>}
      </select>
    </div>
  );
}
