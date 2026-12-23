import type { KeyboardEvent } from 'react';
import type { LiveStore } from '../live/store';
import { hasChannels, isDriverWidget, type SimPanel } from './catalogue';
import type { WallWidget } from './wallView';

/**
 * Stands in for a tile that has hidden nothing, hoisted so it is the same array every render.
 *
 * A fresh `[]` per render would re-run `LiveChart`'s visibility effect on every layout change, and
 * that effect forces a repaint — so a drag anywhere on the wall would repaint every chart on it.
 */
const NO_HIDDEN_CHANNELS: readonly string[] = [];

/**
 * A widget that cannot run here, saying why.
 *
 * The wall is a layout someone arranged and saved, and it is opened against sessions whose
 * collectors differ — so this is a routine state, not an error. Removing the tile instead would
 * silently rewrite their wall and leave them to work out what had gone; a tile that says what it is
 * waiting for is the difference between "this session has no brake data" and "the dashboard is
 * broken".
 */
function UnavailableWidget({ reason }: { reason: string }) {
  return <p className="wall__unavailable">{reason}</p>;
}

interface WallTileProps {
  widget: WallWidget;
  /** Null when this build has no such widget. */
  entry: SimPanel | null;
  title: string;
  titleId: string;
  /** Whether this session reports what the widget draws. */
  isAvailable: boolean;
  isMoving: boolean;
  store: LiveStore;
  driverKey: string;
  onMoveKeyDown: (event: KeyboardEvent) => void;
  onMoveBlur: () => void;
  onRemove: () => void;
  onToggleChannel: (channelId: string) => void;
}

/**
 * What is inside a tile. The element around it belongs to the wall, because the grid needs that one
 * as its direct child to place it and to add the resize handle.
 */
export function WallTile({
  widget,
  entry,
  title,
  titleId,
  isAvailable,
  isMoving,
  store,
  driverKey,
  onMoveKeyDown,
  onMoveBlur,
  onRemove,
  onToggleChannel,
}: WallTileProps) {
  return (
    <>
      <header className="wall__widget-head">
        <button
          type="button"
          className="wall__widget-grip"
          aria-label={`Move ${title}`}
          aria-pressed={isMoving}
          onKeyDown={onMoveKeyDown}
          onBlur={onMoveBlur}
        >
          ⠿
        </button>
        <h3 id={titleId} className="wall__widget-title">
          {title}
        </h3>
        <button
          type="button"
          className="link-button"
          aria-label={`Remove ${title}`}
          onClick={onRemove}
        >
          Remove
        </button>
      </header>

      <div className="wall__widget-body">
        {entry === null ? (
          <UnavailableWidget reason={`This build has no widget called “${widget.widgetId}”.`} />
        ) : !isAvailable ? (
          <UnavailableWidget
            reason={`No collector in this session reports ${entry.title.toLowerCase()}.`}
          />
        ) : !isDriverWidget(entry) ? (
          <entry.component store={store} />
        ) : hasChannels(entry) ? (
          <entry.component
            store={store}
            driverKey={driverKey}
            hiddenChannels={widget.hiddenChannels ?? NO_HIDDEN_CHANNELS}
            onToggleChannel={onToggleChannel}
          />
        ) : (
          <entry.component store={store} driverKey={driverKey} />
        )}
      </div>
    </>
  );
}
