import { staticMiddleware } from 'srvx/static';

/** Every file has a hash of what is in it in its name, so a changed file is another file. */
const YEAR = 365 * 24 * 60 * 60;

/**
 * The files of the build, which the pages ask for below `base`. The folder itself knows nothing of that.
 *
 * @param {string} base With a slash at both ends.
 * @param {string} dir Where they are on disk.
 */
export function files(base, dir) {
  const serve = staticMiddleware({ dir, maxAge: YEAR, immutable: true });

  return (request, next) => {
    const url = new URL(request.url);
    if (!url.pathname.startsWith(base)) {
      return next();
    }

    url.pathname = url.pathname.slice(base.length - 1);
    const { method, headers } = request;
    return serve({ method, headers, url: url.href }, next);
  };
}
