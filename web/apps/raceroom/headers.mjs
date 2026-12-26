/** For every answer. Nothing may show the dashboard inside another page, and it needs none of these devices. */
const ALWAYS = {
  'x-content-type-options': 'nosniff',
  'x-frame-options': 'DENY',
  'referrer-policy': 'same-origin',
  'permissions-policy': 'camera=(), geolocation=(), microphone=(), payment=(), usb=()',
};

async function answer(next) {
  try {
    return await next();
  } catch (error) {
    console.error(error);
    return new Response('The page could not be made.', { status: 500 });
  }
}

/** Puts them on whatever comes back, also from the files on disk. */
export async function secure(_request, next) {
  const response = await answer(next);
  const headers = new Headers(response.headers);
  Object.entries(ALWAYS).forEach(([name, value]) => headers.set(name, value));

  return new Response(response.body, {
    status: response.status,
    statusText: response.statusText,
    headers,
  });
}

/**
 * What the page may load and whom it may talk to: its own files, the hub over HTTP and over a socket,
 * and the read service.
 *
 * @param {{ hubUrl: string, readUrl: string }} config Both origins, as the browser sees them.
 */
export function contentPolicy({ hubUrl, readUrl }) {
  const socket = hubUrl.replace(/^http/, 'ws');
  const fixed = [
    "default-src 'none'",
    "style-src 'self'",
    // Where a line or a bar is drawn is in the attribute of the element.
    "style-src-attr 'unsafe-inline'",
    "font-src 'self'",
    "img-src 'self'",
    `connect-src 'self' ${hubUrl} ${socket} ${readUrl}`,
    "form-action 'self'",
    "base-uri 'none'",
    "frame-ancestors 'none'",
  ];

  /** `nonce` is a new one for each page, and is on every script that the server writes into it. */
  return (nonce) => [...fixed, `script-src 'self' 'nonce-${nonce}'`].join('; ');
}
