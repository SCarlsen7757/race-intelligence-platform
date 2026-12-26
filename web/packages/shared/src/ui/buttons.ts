/** For a button that is gone once it is pressed. The keyboard goes on from what it was in. */
export const passFocusOn = (button: HTMLElement): void =>
  button.parentElement?.closest<HTMLElement>('[tabindex]')?.focus({ preventScroll: true });

/** Whether somebody is still where they pressed something that took a while, and has not gone on to another field. */
export const isStillAt = (element: Element): boolean =>
  document.activeElement === document.body || element.contains(document.activeElement);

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
