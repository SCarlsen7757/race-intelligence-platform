import { NOT_REPORTED } from '../format/format';

/** A position as it is said, such as P3. */
export const formatPlace = (position: number | null | undefined): string =>
  position == null ? NOT_REPORTED : `P${position}`;
