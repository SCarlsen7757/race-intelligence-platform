/** The only paths that are passed on: all replays, and one of them. */
const PATH = /^replays(\/[0-9a-f-]{32,36})?$/;

/** Every request has a body of at most a few words. */
const MAX_BODY = 1000;

const refuse = (status, detail) => Response.json({ detail }, { status });

/** Whether the page that sent this is one of our own. A browser always says where a POST or PATCH comes from. */
function sameOrigin(request) {
  const origin = request.headers.get('origin');
  return (
    origin !== null && URL.canParse(origin) && new URL(origin).host === request.headers.get('host')
  );
}

/**
 * Passes requests for replays on to the replay service, so that it needs no public address of its own.
 *
 * @param {string} base Where the dashboard is, with a slash at both ends.
 * @param {string} replayUrl Where the service is, as this server sees it.
 */
export function replayProxy(base, replayUrl) {
  return async (request, next) => {
    const { pathname } = new URL(request.url);
    const path = pathname.startsWith(base) ? pathname.slice(base.length) : '';
    if (!PATH.test(path)) {
      return next();
    }

    const reads = request.method === 'GET';
    if (!reads && request.method !== 'POST' && request.method !== 'PATCH') {
      return refuse(405, 'Not possible for a replay.');
    }

    if (!reads && !sameOrigin(request)) {
      return refuse(403, 'Only the dashboard can control a replay.');
    }

    const length = Number(request.headers.get('content-length') ?? Number.NaN);
    if (!reads && !(length <= MAX_BODY)) {
      return refuse(413, 'The request is too long.');
    }

    try {
      const answer = await fetch(new URL(`/api/${path}`, replayUrl), {
        method: request.method,
        ...(reads
          ? {}
          : { body: await request.text(), headers: { 'content-type': 'application/json' } }),
        signal: AbortSignal.timeout(15_000),
      });

      return new Response(await answer.text(), {
        status: answer.status,
        headers: {
          'content-type': answer.headers.get('content-type') ?? 'application/json',
          'cache-control': 'no-store',
        },
      });
    } catch {
      return refuse(502, 'The replay service does not answer.');
    }
  };
}
