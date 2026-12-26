import { passFocusOn } from './buttons';

/** For what could not be loaded. */
export const TryAgain = ({ retry }: { retry: () => void }) => (
  <button
    type="button"
    className="button"
    onClick={({ currentTarget }) => {
      passFocusOn(currentTarget);
      retry();
    }}
  >
    Try again
  </button>
);
