import { formatSigned } from '../format/format';
import type { Loss } from '../lap/losses';
import type { Part } from './comparison';
import type { LapMeasure, LapTrace } from './simLaps';
import { formatPlace, formatStretch, type Track } from './track';

interface LossListProps {
  track: Track;
  losses: readonly Loss[];
  part: Part | null;
  onLoss: (loss: Loss) => void;
}

/** The places to look at first. */
export function LossList({ track, losses, part, onLoss }: LossListProps) {
  return (
    <section className="losses" aria-labelledby="losses">
      <h2 id="losses">Largest losses</h2>
      {losses.length === 0 ? (
        <p>None</p>
      ) : (
        <ol>
          {losses.map((loss) => (
            <li key={loss.from}>
              <button
                type="button"
                aria-pressed={part?.[0] === loss.from && part[1] === loss.to}
                onClick={() => onLoss(loss)}
              >
                <b className="lost">{formatSigned(loss.seconds, 3)}</b>{' '}
                <span>{formatStretch(track, [loss.from, loss.to])}</span>
              </button>
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}

/** The one measure every simulator has. */
export const TIME: LapMeasure = {
  name: 'Time',
  unit: 's',
  decimals: 3,
  about: 'How long the car took through the marked part.',
  of: (lap, from, to) => lap.elapsed[to]! - lap.elapsed[from]!,
};

interface MeasuresProps {
  track: Track;
  measures: readonly LapMeasure[];
  part: Part;
  lap: LapTrace;
  lapName: string;
  reference: LapTrace | null;
  referenceName: string | null;
}

/** What the two laps did in the marked part, in numbers. */
export function Measures(props: MeasuresProps) {
  const { track, measures, part, lap, reference } = props;

  return (
    <table className="measures">
      <caption>{formatStretch(track, part)}</caption>
      <thead>
        <tr>
          <td />
          <th scope="col">{props.lapName}</th>
          {reference !== null && (
            <>
              <th scope="col">{props.referenceName}</th>
              <th scope="col">Difference</th>
            </>
          )}
        </tr>
      </thead>
      <tbody>
        {[TIME, ...measures].map((measure) => {
          const value = known(measure.of(lap, ...part));
          const other = reference === null ? null : known(measure.of(reference, ...part));

          return (
            <tr key={measure.name}>
              <th scope="row">{measure.name}</th>
              <td>{format(track, measure, value)}</td>
              {reference !== null && (
                <>
                  <td>{format(track, measure, other)}</td>
                  <td className={measure === TIME ? tone(value, other) : undefined}>
                    {value !== null && other !== null && difference(track, measure, value, other)}
                  </td>
                </>
              )}
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}

const known = (value: number | null): number | null =>
  value === null || Number.isNaN(value) ? null : value;

function tone(value: number | null, other: number | null): string | undefined {
  return value === null || other === null || value === other
    ? undefined
    : value > other
      ? 'lost'
      : 'won';
}

function format(track: Track, measure: LapMeasure, value: number | null): string {
  if (value === null) {
    return 'None';
  }

  return measure.place === true
    ? formatPlace(track, value)
    : `${value.toFixed(measure.decimals)} ${measure.unit}`;
}

function difference(track: Track, measure: LapMeasure, value: number, other: number): string {
  if (measure.place !== true) {
    return `${formatSigned(value - other, measure.decimals)} ${measure.unit}`;
  }

  const apart = formatPlace(track, Math.abs(value - other));

  return apart === formatPlace(track, 0)
    ? 'Same place'
    : `${apart} ${value > other ? 'later' : 'earlier'}`;
}
