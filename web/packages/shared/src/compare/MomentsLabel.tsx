import type { CompareChange } from './comparison';
import type { MarkedMoments } from './useMoments';

/** Says what is marked, also when it was done in a chart that is not on screen. */
export function MomentsLabel({
  marked: { name, moments, problem, retry },
  onSearch,
}: {
  marked: MarkedMoments;
  onSearch: (change: CompareChange) => void;
}) {
  if (name === null) {
    return null;
  }

  return (
    <div className="moments" role="group" aria-label="Moments">
      <span>
        <b>{name}</b>
        {problem !== null
          ? ' could not be loaded'
          : moments !== null && !moments.marks.includes(1) && ' not on this lap'}
      </span>
      {retry !== null && (
        <button type="button" className="button" onClick={retry}>
          Try again
        </button>
      )}
      <button type="button" className="button" onClick={() => onSearch({ moments: undefined })}>
        Clear
      </button>
    </div>
  );
}
