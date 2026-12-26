/** The admin half of `RaceIntelligence.Identity.Api`. */

export interface Account {
  readonly userName: string | null;
  readonly needsSetup: boolean;
}

export interface Sim {
  readonly key: string;
  readonly name: string;
}

export interface SimAccount {
  readonly simKey: string;
  readonly simDriverId: string;
}

export interface CollectorKey {
  readonly id: string;
  readonly label: string;
  readonly createdAt: string;
  readonly revokedAt: string | null;
}

export interface Driver {
  readonly id: string;
  readonly displayName: string;
  readonly aliases: readonly SimAccount[];
  readonly uploadSims: readonly string[];
  readonly keys: readonly CollectorKey[];
}

export interface IssuedKey {
  readonly key: CollectorKey;
  readonly secret: string;
}

/** A refusal, with a message that can be shown as it is. */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
  }
}

const call = <T>(method: string, path: string, body?: unknown): Promise<T> =>
  ask<T>(method, `${import.meta.env.BASE_URL}api/v1${path}`, body);

async function ask<T>(method: string, address: string, body?: unknown): Promise<T> {
  let response: Response;
  try {
    response = await fetch(address, {
      method,
      // The server never does this, but a login in front of it does when that has ended.
      redirect: 'manual',
      ...(body === undefined
        ? {}
        : { headers: { 'content-type': 'application/json' }, body: JSON.stringify(body) }),
    });
  } catch {
    throw new ApiError(0, 'The server did not answer. Check that it is running, then try again.');
  }

  if (response.type === 'opaqueredirect') {
    throw new ApiError(0, 'Your login has ended. Reload the page to sign in again.');
  }

  if (!response.ok) {
    throw new ApiError(response.status, await describe(response));
  }

  return (response.status === 204 ? undefined : await response.json()) as T;
}

async function describe(response: Response): Promise<string> {
  if (response.status === 429) {
    return 'Too many attempts. Wait a minute, then try again.';
  }

  const problem = (await response.json().catch(() => null)) as {
    title?: string;
    detail?: string;
  } | null;
  return problem?.detail ?? problem?.title ?? `The server answered with error ${response.status}.`;
}

const driver = (id: string) => `/people/${id}`;

export const api = {
  account: () => call<Account>('GET', '/account'),
  setUp: (code: string, userName: string, password: string) =>
    call<Account>('POST', '/setup', { code, userName, password }),
  signIn: (userName: string, password: string) =>
    call<Account>('POST', '/sign-in', { userName, password }),
  signOut: () => call<void>('POST', '/sign-out'),

  /** Not only the portal's, because the landing page has them too. */
  sims: () => ask<Sim[]>('GET', '/sims'),
  drivers: () => call<Driver[]>('GET', '/people'),
  addDriver: (displayName: string) => call<Driver>('POST', '/people', { displayName }),
  rename: (id: string, displayName: string) => call<void>('PATCH', driver(id), { displayName }),

  setUpload: (id: string, simKey: string, allowed: boolean) =>
    call<void>('PUT', `${driver(id)}/uploads/${encodeURIComponent(simKey)}`, { allowed }),

  createKey: (id: string, label: string) =>
    call<IssuedKey>('POST', `${driver(id)}/keys`, { label }),
  revokeKey: (id: string, keyId: string) => call<void>('DELETE', `${driver(id)}/keys/${keyId}`),

  linkAccount: (id: string, simKey: string, simDriverId: string) =>
    call<Driver>('POST', `${driver(id)}/aliases`, { simKey, simDriverId }),
  unlinkAccount: (id: string, { simKey, simDriverId }: SimAccount) =>
    call<void>(
      'DELETE',
      `${driver(id)}/aliases?${new URLSearchParams({ simKey, simDriverId }).toString()}`,
    ),
};
