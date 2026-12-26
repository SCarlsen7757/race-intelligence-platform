import { here } from '../config/here';
import { problemDetail } from '../history/client';

/** One replay, as `RaceIntelligence.Replay.RaceRoom` reports it. */
export interface ReplayStatus {
  replayId: string;
  /** The stored session that is played. */
  sessionId: string;
  state: 'Playing' | 'Paused' | 'Ended' | 'Failed';
  speed: number;
  positionSeconds: number;
  durationSeconds: number;
  /** Which car of the stored session is which driver here. Those with telemetry come first. */
  drivers: readonly { entryNumber: number; driverKey: string }[];
}

async function send(path: string, init?: RequestInit): Promise<ReplayStatus> {
  const response = await fetch(here(path), init);
  if (!response.ok) {
    throw new Error(await problemDetail(response));
  }

  return (await response.json()) as ReplayStatus;
}

const json = (method: 'POST' | 'PATCH', body: unknown): RequestInit => ({
  method,
  headers: { 'content-type': 'application/json' },
  body: JSON.stringify(body),
});

/** Starts playing a stored session, or joins the replay of it that is playing already. */
export const startReplay = (sessionId: string) => send('replays', json('POST', { sessionId }));

export const readReplay = (replayId: string) => send(`replays/${replayId}`);

/** Changes it for everybody who is watching. */
export const controlReplay = (replayId: string, change: { paused?: boolean; speed?: number }) =>
  send(`replays/${replayId}`, json('PATCH', change));

const ROOM = 'replay-';

/** A stored driver in a replay. */
export const driverKeyOf = (replay: ReplayStatus, entryNumber: number) =>
  replay.drivers.find((driver) => driver.entryNumber === entryNumber)?.driverKey ?? null;

/** The number that the driver was stored with. */
export const entryNumberOf = (replay: ReplayStatus, driverKey: string) =>
  replay.drivers.find((driver) => driver.driverKey === driverKey)?.entryNumber;

/** The live session that shows this replay. */
export const roomIdOf = (replay: ReplayStatus) => ROOM + replay.replayId.replaceAll('-', '');

/** The replay that this live session shows, or null when it is being driven now. */
export const replayIdOf = (roomId: string) =>
  roomId.startsWith(ROOM) ? roomId.slice(ROOM.length) : null;
