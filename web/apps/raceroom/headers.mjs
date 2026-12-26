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

const PAGE = [
  "default-src 'none'",
  "style-src 'self'",
  // Where a line or a bar is drawn is in the attribute of the element.
  "style-src-attr 'unsafe-inline'",
  "font-src 'self'",
  // RaceRoom's own pictures of cars and tracks. The first sends the browser on to the second.
  "img-src 'self' https://game.raceroom.com https://game.raceroomracing.com",
  // The hub's socket too.
  "connect-src 'self'",
  "form-action 'self'",
  "base-uri 'none'",
  "frame-ancestors 'none'",
];

/**
 * What a page may load and whom it may talk to, which is only its own address. The pictures are the exception, and
 * their site is not told which page they are on, because of the referrer policy above.
 *
 * @param {string} nonce A new one for each page. It is on every script that the server writes into it.
 */
export const contentPolicy = (nonce) => [...PAGE, `script-src 'self' 'nonce-${nonce}'`].join('; ');
