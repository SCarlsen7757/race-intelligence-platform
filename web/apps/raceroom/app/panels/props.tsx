import type {
  RoomPanelProps,
  ChannelPanelProps as SharedChannelPanelProps,
  SimPanelProps as SharedSimPanelProps,
} from '@race-intelligence/shared/wall/catalogue.ts';
import type { ComponentType } from 'react';
import { useRaceRoomStore } from '../telemetry/hooks';
import type { RaceRoomStore } from '../telemetry/store';

/** What the wall hands a panel, with the store as the one that holds RaceRoom's telemetry. */
export interface SimPanelProps extends SharedSimPanelProps {
  store: RaceRoomStore;
}

export interface ChannelPanelProps extends SharedChannelPanelProps {
  store: RaceRoomStore;
}

/**
 * Makes a RaceRoom panel one the shared wall can mount.
 *
 * The wall knows only the shared store, so the panel gets RaceRoom's from the context instead. Call
 * it at module scope: a component made during render is a new one every time, and would remount.
 */
export function withStore<P extends SimPanelProps>(
  Panel: ComponentType<P>,
): ComponentType<Omit<P, 'store'> & RoomPanelProps> {
  return function RaceRoomPanel(props) {
    const store = useRaceRoomStore();
    // TypeScript cannot see that taking `store` off P and putting it back is P again.
    return <Panel {...({ ...props, store } as unknown as P)} />;
  };
}
