import type { CSSProperties } from 'react';
import { formatNumber } from '@race-intelligence/shared/format/format.ts';
import type { ChartProps } from '@race-intelligence/shared/layout/catalogue.ts';
import { pick, widthOf, type ChartPart } from '@race-intelligence/shared/layout/parts.ts';
import { FULL_THROTTLE, PRESSED } from '../laps/conditions';
import type { LapDriving } from '../telemetry/contracts';
import { useCarView } from './carView';
import { useDriving } from './StoredCar';
import { Missing } from './WheelTrends';

const GEARS = 'gears';

export const PEDALS_AND_GEARS: readonly ChartPart[] = [
  { id: 'lap', name: 'Lap', about: 'Its number.', always: true, fixed: true, width: 40 },
  {
    id: 'fullThrottle',
    name: 'Full throttle',
    about: `More than ${FULL_THROTTLE} % throttle.`,
    width: 62,
  },
  { id: 'braking', name: 'Braking', about: `More than ${PRESSED} % brake.`, width: 62 },
  { id: 'noPedals', name: 'No pedals', about: `No more than ${PRESSED} % of either.`, width: 58 },
  { id: 'bothPedals', name: 'Both pedals', about: `More than ${PRESSED} % of each.`, width: 58 },
  {
    id: GEARS,
    name: 'Gears',
    about: 'Each gear. A gear change counts as the gear before it.',
    width: 250,
  },
];

type Pedals = 'fullThrottle' | 'braking' | 'noPedals' | 'bothPedals';

const percent = (samples: number, of: number) =>
  formatNumber(of === 0 ? null : (samples * 100) / of, 0);

/** The share of every lap that the driver used the pedals, and was in each gear. */
export function PedalsAndGears({ show }: ChartProps) {
  const { lap: chosen, onLap } = useCarView();
  const laps = useDriving();
  if (laps.length === 0) {
    return <Missing name="Pedals and gears" />;
  }

  const gears = Array.from(
    { length: Math.max(...laps.map((lap) => lap.gears.length)) },
    (_, i) => i,
  );
  const columns = pick(PEDALS_AND_GEARS, show).filter(({ id }) => id !== GEARS || gears.length > 0);
  const hasGears = columns.some(({ id }) => id === GEARS);

  const cells = (id: string, lap: LapDriving) => {
    if (id === 'lap') {
      return (
        <th key={id} scope="row">
          <button type="button" aria-pressed={lap.lapNumber === chosen}>
            {lap.lapNumber}
          </button>
        </th>
      );
    }
    if (id !== GEARS) {
      return <td key={id}>{percent(lap[id as Pedals], lap.withPedals)}</td>;
    }

    const all = lap.gears.reduce((sum, samples) => sum + samples, 0);
    return gears.map((i) => <td key={i}>{percent(lap.gears[i] ?? 0, all)}</td>);
  };

  return (
    <div
      className="pedals-gears fits"
      style={{ '--chosen-wide': widthOf(columns, show) } as CSSProperties}
    >
      <table>
        <caption className="visually-hidden">Pedals and gears</caption>
        {columns.map(({ id }) => (
          <colgroup key={id} span={id === GEARS ? gears.length : 1} />
        ))}
        <thead>
          <tr>
            {columns.map(({ id, name }) =>
              id === GEARS ? (
                <th key={id} scope="colgroup" colSpan={gears.length}>
                  Gear, %
                </th>
              ) : (
                <th key={id} scope="col" rowSpan={hasGears ? 2 : 1}>
                  {id === 'lap' ? name : `${name}, %`}
                </th>
              ),
            )}
          </tr>
          {hasGears && (
            <tr>
              {gears.map((i) => (
                <th key={i} scope="col">
                  {i + 1}
                </th>
              ))}
            </tr>
          )}
        </thead>
        <tbody>
          {laps.map((lap) => (
            <tr
              key={lap.lapNumber}
              data-selected={lap.lapNumber === chosen}
              onClick={() => onLap?.(lap.lapNumber)}
            >
              {columns.map(({ id }) => cells(id, lap))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
