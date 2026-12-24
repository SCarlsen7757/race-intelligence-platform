import { problemDetail } from '../history/client';

/** One replay, as `RaceIntelligence.Replay.RaceRoom` reports it. */
export interface ReplayStatus {
  replayId: string;
  /** The stored session that is played. */
  recordingId: string;
  state: 'Playing' | 'Paused' | 'Ended' | 'Failed';
  speed: number;
  positionSeconds: number;
  durationSeconds: number;
}

async function send(path: string, init?: RequestInit): Promise<ReplayStatus> {
  const response = await fetch(path, init);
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
export const startReplay = (recordingId: string) => send('/replays', json('POST', { recordingId }));

export const readReplay = (replayId: string) => send(`/replays/${replayId}`);

/** Changes it for everybody who is watching. */
export const controlReplay = (replayId: string, change: { paused?: boolean; speed?: number }) =>
  send(`/replays/${replayId}`, json('PATCH', change));

const ROOM = 'replay-';

/** The live session that shows this replay. */
export const roomIdOf = (replay: ReplayStatus) => ROOM + replay.replayId.replaceAll('-', '');

/** The replay that this live session shows, or null when it is being driven now. */
export const replayIdOf = (roomId: string) =>
  roomId.startsWith(ROOM) ? roomId.slice(ROOM.length) : null;
