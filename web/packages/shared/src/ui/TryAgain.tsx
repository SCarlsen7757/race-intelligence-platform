/** For what could not be loaded. */
export const TryAgain = ({ retry }: { retry: () => void }) => (
  <button type="button" className="button" onClick={retry}>
    Try again
  </button>
);
