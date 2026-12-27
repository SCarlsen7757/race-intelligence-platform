/**
 * Reading sessions that have already happened.
 *
 * **The first HTTP in this app.** Everything else on screen arrives over one WebSocket, and that
 * was a deliberate property rather than an accident — but a socket can only carry what is
 * happening now, and none of the charts that plot a stint or a session can be answered by a
 * thirty-second rolling window.
 *
 * **No query library.** TanStack Router's loaders already give caching, dedupe-on-preload and
 * pending states, and this data is immutable once written, which is the case a query cache earns
 * least. Adding one would be a sixth runtime dependency for behaviour the router already has.
 */

import type {
  CarTiming,
  StoredLap,
  StoredTelemetry,
  StoredTrend,
  StoredSessionPage,
  StoredSession,
} from './contracts';
import { here } from '../config/here';

/**
 * A read that failed, carrying the status so a caller can tell "no such session" from "the service
 * is down" — the two produce very different things to put on screen.
 */
export class ReadApiError extends Error {
  constructor(
    readonly status: number,
    readonly path: string,
    message: string,
  ) {
    super(message);
    this.name = 'ReadApiError';
  }

  /**
   * Whether this was a 404, i.e. the thing asked for does not exist rather than could not be fetched.
   * The router looks for this name too, and then shows the page for an address that does not exist.
   */
  get isNotFound(): boolean {
    return this.status === 404;
  }
}

/** So long no answer takes, all of it. Without an end nobody would ever be offered to try again. */
const TOO_LONG_MS = 60_000;

/**
 * One GET against the read API, which is below the dashboard of its game.
 *
 * The error path reads the body before throwing because the API answers failures with RFC 7807
 * problem documents, and their `detail` is written to be shown — "That lap holds 41000 samples;
 * this endpoint serves at most 36000 at a time" is worth surfacing rather than replacing with
 * "request failed".
 */
export async function getJson<T>(
  path: string,
  signal?: AbortSignal,
  priority: RequestPriority = 'auto',
): Promise<T> {
  const tooLong = AbortSignal.timeout(TOO_LONG_MS);
  const response = await fetch(here(path), {
    signal: signal === undefined ? tooLong : AbortSignal.any([signal, tooLong]),
    priority,
    headers: { accept: 'application/json' },
  });

  if (!response.ok) {
    throw new ReadApiError(response.status, path, await problemDetail(response));
  }

  return (await response.json()) as T;
}

/** The reason a service gives for refusing, which is written to be shown. */
export async function problemDetail(response: Response): Promise<string> {
  try {
    const body: unknown = await response.json();
    if (typeof body === 'object' && body !== null && 'detail' in body) {
      const detail = (body as { detail?: unknown }).detail;
      if (typeof detail === 'string' && detail !== '') {
        return detail;
      }
    }
  } catch {
    // A non-JSON error body is not itself an error worth reporting — the status is the fact that
    // matters, and it is already on the exception.
  }

  return `Request failed with status ${response.status}.`;
}

/** Options for {@link fetchSessions}. */
export interface FetchSessionsOptions {
  /** How many to return. The server clamps this, and refuses anything outside its range. */
  readonly limit?: number;
  /** Exclusive start-time filter, or the timestamp from the previous page. */
  readonly before?: string;
  /** Include the previous page's last id to continue through tied start times. */
  readonly beforeId?: string;
  /** Only those on this layout. */
  readonly layoutId?: string;
  readonly signal?: AbortSignal;
}

/** A page of sessions, newest first. */
export function fetchSessions(options: FetchSessionsOptions = {}): Promise<StoredSessionPage> {
  const query = new URLSearchParams();
  if (options.limit !== undefined) {
    query.set('limit', String(options.limit));
  }
  if (options.before !== undefined) {
    query.set('before', options.before);
  }
  if (options.beforeId !== undefined) {
    query.set('beforeId', options.beforeId);
  }
  if (options.layoutId !== undefined) {
    query.set('layoutId', options.layoutId);
  }

  const suffix = query.size > 0 ? `?${query.toString()}` : '';
  return getJson<StoredSessionPage>(`api/v1/sessions${suffix}`, options.signal);
}

/** One session, by its own id or that of a recording of it. Throws a {@link ReadApiError} with `isNotFound` when there is none. */
export function fetchSession(id: string, signal?: AbortSignal): Promise<StoredSession> {
  return getJson<StoredSession>(`api/v1/sessions/${id}`, signal);
}

/** Every lap of its driver, in lap order. */
export function fetchLaps(recordingId: string, signal?: AbortSignal): Promise<StoredLap[]> {
  return getJson<StoredLap[]>(`api/v1/recordings/${recordingId}/laps`, signal);
}

/** The laps of everybody in the session. Empty when the timing was not saved. */
export function fetchTiming(sessionId: string, signal?: AbortSignal): Promise<CarTiming[]> {
  return getJson<CarTiming[]>(`api/v1/sessions/${sessionId}/timing`, signal);
}

/**
 * Which laps of a recording actually have telemetry.
 *
 * Not the same list as {@link fetchLaps} returns, and the difference is real: a lap row is written
 * when a lap completes, samples arrive throughout. A picker offering laps to chart wants this one.
 */
export function fetchSampledLapNumbers(
  recordingId: string,
  signal?: AbortSignal,
): Promise<number[]> {
  return getJson<number[]>(`api/v1/recordings/${recordingId}/telemetry/laps`, signal);
}

/**
 * How a whole session went, in about 2,000 steps. For the channels in `highest` it is the highest of
 * each step, and for the others one sample.
 */
export function fetchTrend(
  recordingId: string,
  channels: readonly string[],
  highest: readonly string[],
  signal?: AbortSignal,
): Promise<StoredTrend> {
  return getJson<StoredTrend>(
    `api/v1/recordings/${recordingId}/telemetry/trend?channels=${channels.join(',')}&highest=${highest.join(',')}`,
    signal,
  );
}

/**
 * Reads the named channels for several laps. The service returns distinct laps in ascending order.
 *
 * With `every` it is one part in so many of the samples, in runs of a few that follow each other. Without it
 * all of them, and then of a few laps at most.
 */
export function fetchLapsTelemetry(
  recordingId: string,
  lapNumbers: readonly number[],
  channels: readonly string[],
  signal?: AbortSignal,
  priority?: RequestPriority,
  every?: number,
): Promise<StoredTelemetry> {
  const part = every === undefined ? '' : `&every=${every}`;
  return getJson<StoredTelemetry>(
    `api/v1/recordings/${recordingId}/telemetry?lap=${lapNumbers.join(',')}&channels=${channels.join(',')}${part}`,
    signal,
    priority,
  );
}
