import { problemDetail } from '../history/client';

/** One replay, as `RaceIntelligence.Replay.RaceRoom` reports it. */
export interface ReplayStatus {
  /** Also the id of its live session. */
  replayId: string;
  /** The stored session that is played. */
  sessionId: string;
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
export const startReplay = (sessionId: string) => send('/replays', json('POST', { sessionId }));

export const readReplay = (replayId: string) => send(`/replays/${replayId}`);

/** Changes it for everybody who is watching. */
export const controlReplay = (replayId: string, change: { paused?: boolean; speed?: number }) =>
  send(`/replays/${replayId}`, json('PATCH', change));

/** How a live session names its replay. The hub writes the id without dashes. */
export const roomIdOf = (replay: ReplayStatus) => replay.replayId.replaceAll('-', '');
