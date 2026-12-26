import type { IssuedKey } from './api';

/** The address of this page, unless that only works on the computer that it is open on. */
export const addressFor = ({ hostname, origin }: Pick<Location, 'hostname' | 'origin'>): string =>
  /^(localhost|.+\.localhost|127\..+|\[::1\])$/.test(hostname) ? '' : origin;

/** The address without a path, so that it does not matter which page of the server it was copied from. */
export function serverOf(address: string): string | null {
  // `http:8080` is an address too, but not the one that somebody meant.
  return /^\s*https?:\/\//.test(address) ? (URL.parse(address)?.origin ?? null) : null;
}

/**
 * `appsettings.json`, which the collector of that simulator reads from beside itself. The tests of both sides read
 * `tests/RaceIntelligence.Collector.Tests/collector-settings.json`, so that they stay the same.
 */
export function settingsText({
  server,
  sim,
  clientId,
  issued,
}: {
  server: string;
  sim: string;
  clientId: string;
  issued: IssuedKey;
}): string {
  const settings = {
    Collector: {
      Ingest: { BaseUrl: `${server}/${sim}/ingest/`, ApiKey: issued.secret },
      Live: {
        BaseUrl: `${server}/`,
        ApiKey: issued.secret,
        ClientId: clientId,
        ClientName: issued.key.label,
      },
    },
  };
  return `${JSON.stringify(settings, null, 2)}\n`;
}
