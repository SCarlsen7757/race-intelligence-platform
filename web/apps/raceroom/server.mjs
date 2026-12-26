/**
 * The server of the built dashboard. `dist/server/server.js` only exports a function that answers requests, so
 * something has to listen, and to serve the files that the pages ask for.
 *
 * It reads PORT, HOST and REPLAY_URL when it starts, and the settings of whoever runs it for every page. It knows no address of its own: the page talks to the one it
 * came from, where the gateway passes everything else on.
 */
import { randomBytes } from 'node:crypto';
import { fileURLToPath } from 'node:url';

import { serve } from 'srvx';

import { BASE } from './base.ts';
import handler from './dist/server/server.js';
import { files } from './files.mjs';
import { contentPolicy, secure } from './headers.mjs';
import { replayProxy } from './replayProxy.mjs';
import { configScript, settingsReader } from './settings.ts';

// Next to this file, wherever the process is started from.
const clientDir = fileURLToPath(new URL('./dist/client', import.meta.url));

const port = Number(process.env.PORT ?? 3000);

// Not only localhost, which nothing outside a container could reach.
const hostname = process.env.HOST ?? '0.0.0.0';

// Optional. Without it nobody can play a stored session, and the dashboard does not offer it.
const replayUrl = process.env.REPLAY_URL?.trim() || null;

// `compose.raceroom.yml` puts the folder there. It is the folder and not the file, because an editor can save by putting
// a new file in the place of the old one, and the container would keep the old one.
const settings = settingsReader(
  '/settings/dashboard.json',
  fileURLToPath(new URL('./dashboard.json', import.meta.url)),
  console.log,
);

// In the page and not in a file of its own, so that it is known before anything is drawn.
const config = () => configScript({ replays: replayUrl !== null, ...settings() });

/**
 * Answers with a page, and puts the config into it on its way out.
 *
 * A response rewrite rather than something the app renders, so that no application code has to know
 * this process exists — the app reads a global and does not care who set it. What the app is told is
 * the nonce, in `router.tsx`, because it has scripts of its own to put it on.
 */
async function page(request) {
  const nonce = randomBytes(16).toString('base64');
  const response = await handler.fetch(request, { context: { nonce } });

  if (!response.headers.get('content-type')?.includes('text/html')) {
    return response;
  }

  const headers = new Headers(response.headers);
  headers.set('content-security-policy', contentPolicy(nonce));
  // It names the files of this build, and the next one has others.
  headers.set('cache-control', 'no-cache');
  const html = await response.text();

  return new Response(
    html.replace('<head>', () => `<head><script nonce="${nonce}">${config()}</script>`),
    { status: response.status, headers },
  );
}

const server = serve({
  port,
  hostname,
  // What is no file and no replay is a page.
  middleware: [
    secure,
    files(BASE, clientDir),
    ...(replayUrl === null ? [] : [replayProxy(BASE, replayUrl)]),
  ],
  fetch: page,
});

await server.ready();
console.log(`dashboard listening on http://${hostname}:${port}${BASE}`);
console.log(`  replays: ${replayUrl ?? 'off'}`);
// So that the log says at once what is wrong with them.
settings();
