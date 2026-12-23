import type { SimDefinition } from '../sim/sim';
import { findPanel } from './catalogue';
import { fitWidget } from './geometry';
import { readViewFile } from './viewFile';
import type { WallWidget } from './wallView';

/**
 * What an import has to say for itself.
 *
 * Shown on the wall rather than through `ErrorBanner`, which is fed exclusively by the hub — its
 * state is a `LiveErrorMessage` carrying a `LiveErrorCode` off the socket, and it branches on those
 * codes. Pushing a local complaint through it would mean inventing a wire code for something that
 * never crossed the wire, and would put "the file you chose is not JSON" in the same place as "the
 * room closed". A message about a file belongs beside the button that read the file.
 */
export interface ImportNotice {
  tone: 'info' | 'warn';
  text: string;
}

/**
 * Reads a chosen file into a wall.
 *
 * `widgets` is null when the file was refused. The caller then leaves the arrangement as it was:
 * choosing the wrong file must never cost somebody the layout they already had, because there is no
 * undo and the file they wanted may be the one they cannot find.
 */
export async function importWall(
  file: File,
  sim: SimDefinition,
): Promise<{ widgets: WallWidget[] | null; notice: ImportNotice }> {
  const result = readViewFile(await file.text(), (widgetId) => findPanel(sim, widgetId) !== null);

  if (!result.ok) {
    return { widgets: null, notice: { tone: 'warn', text: result.reason } };
  }

  // Said in one breath, because they are one event. A wall can arrive from another simulator *and*
  // carry a widget this build has never heard of, and two banners for one import would read as two
  // problems.
  const notes: string[] = [];

  if (result.gameKey !== null && result.gameKey !== sim.gameKey) {
    notes.push(
      `This wall was saved for ${result.gameKey}. Widgets this session cannot feed will say so.`,
    );
  }

  if (result.dropped.length > 0) {
    notes.push(
      `Dropped ${result.dropped.length === 1 ? 'a widget' : 'widgets'} this build does not have: ${result.dropped.join(', ')}.`,
    );
  }

  return {
    widgets: result.view.widgets.map((widget) => fitWidget(widget, sim)),
    notice:
      notes.length === 0
        ? { tone: 'info', text: `Loaded ${result.name ?? 'the wall'}.` }
        : { tone: 'warn', text: notes.join(' ') },
  };
}
