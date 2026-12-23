import type { ComponentProps, KeyboardEvent, Ref } from 'react';
import type { ResizeHandleAxis } from 'react-grid-layout';

interface ResizeHandleProps extends Omit<ComponentProps<'button'>, 'ref' | 'onKeyDown' | 'onBlur'> {
  axis: ResizeHandleAxis;
  /** What `react-resizable` attaches to keep pointer resize working. */
  ref: Ref<HTMLElement>;
  onKeyDown: (event: KeyboardEvent, instanceId: string) => void;
  onBlur: (instanceId: string) => void;
}

/**
 * The tile's resize handle as a real, focusable button rather than `react-resizable`'s default
 * unfocusable span. The class name is the library's own, so its hit-testing and
 * `.wall__grid .react-grid-item > .react-resizable-handle` in `styles.css` both still apply.
 *
 * One function renders the handle for every tile and is not told which tile it is for, so the
 * instance id is read at event time from the tile the button sits in
 * (`.wall__widget[data-widget-instance-id]`).
 *
 * `rest` has to reach the button: `react-resizable` clones this element with its own `onMouseDown`,
 * `onMouseUp` and `onTouchEnd`, and those are what make the handle respond to a pointer.
 */
export function ResizeHandle({ axis, ref, onKeyDown, onBlur, ...rest }: ResizeHandleProps) {
  return (
    <button
      {...rest}
      type="button"
      ref={ref as Ref<HTMLButtonElement>}
      className={`react-resizable-handle react-resizable-handle-${axis}`}
      aria-label="Resize"
      onKeyDown={(event) => {
        const instanceId = instanceIdAround(event.currentTarget);
        if (instanceId !== undefined) {
          onKeyDown(event, instanceId);
        }
      }}
      onBlur={(event) => {
        const instanceId = instanceIdAround(event.currentTarget);
        if (instanceId !== undefined) {
          onBlur(instanceId);
        }
      }}
    />
  );
}

function instanceIdAround(element: HTMLElement): string | undefined {
  return element.closest<HTMLElement>('.wall__widget')?.dataset.widgetInstanceId;
}
