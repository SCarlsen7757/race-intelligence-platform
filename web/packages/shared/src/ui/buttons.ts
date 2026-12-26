/** For a button that is gone once it is pressed. The keyboard goes on from what it was in. */
export const passFocusOn = (button: HTMLElement): void =>
  button.parentElement?.closest<HTMLElement>('[tabindex]')?.focus({ preventScroll: true });

/** With one of these the arrow keys belong to the browser or the system, such as Alt and left to go back. */
export const isShortcut = ({
  altKey,
  ctrlKey,
  metaKey,
}: {
  altKey: boolean;
  ctrlKey: boolean;
  metaKey: boolean;
}): boolean => altKey || ctrlKey || metaKey;
