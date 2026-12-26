import type { ComponentProps } from 'react';

/**
 * For a button that cannot always be used. It stays where the keyboard is: `disabled` would throw the focus
 * away, and whoever pressed it would begin at the top of the page again.
 */
export const MaybeButton = ({
  isPossible,
  onClick,
  ...props
}: Omit<ComponentProps<'button'>, 'type' | 'disabled'> & { isPossible: boolean }) => (
  <button
    {...props}
    type="button"
    aria-disabled={!isPossible}
    onClick={isPossible ? onClick : undefined}
  />
);
