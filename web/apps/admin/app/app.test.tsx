import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import type { Account, Driver } from './api';
import { App } from './App';
import { addressFor, serverOf } from './settingsText';

/** Just enough of the service to use the portal against. */
class FakeService {
  account: Account = { userName: 'admin', needsSetup: false };
  drivers: Driver[] = [];
  readonly calls: string[] = [];
  refuse: { path: string; status: number; detail: string } | null = null;

  readonly fetch = (input: RequestInfo | URL, init?: RequestInit): Promise<Response> => {
    // The simulators are the only thing that is not the portal's own.
    const path = (input as string).replace(/^\/admin\/api\/v1(?!\/sims)/, '');
    const method = init?.method ?? 'GET';
    const body = JSON.parse((init?.body as string | undefined) ?? '{}') as Record<string, string>;
    this.calls.push(`${method} ${path}`);

    if (this.refuse?.path === path) {
      return Promise.resolve(
        Response.json({ detail: this.refuse.detail }, { status: this.refuse.status }),
      );
    }

    return Promise.resolve(this.answer(method, path, body));
  };

  private answer(method: string, path: string, body: Record<string, string>): Response {
    const [, area, id, part, item] = path.split('/');

    switch (`${method} ${area}${part ? `/${part}` : ''}`) {
      case 'GET account':
        return Response.json(this.account);
      case 'POST setup':
      case 'POST sign-in':
        this.account = { userName: body.userName!, needsSetup: false };
        return Response.json(this.account);
      case 'POST sign-out':
        return new Response(null, { status: 204 });
      case 'GET sims':
        return Response.json([{ key: 'raceroom', name: 'RaceRoom' }]);
      case 'GET people':
        return Response.json(this.drivers);
      case 'POST people': {
        const added = driver({ id: 'new', displayName: body.displayName! });
        this.drivers = [...this.drivers, added];
        return Response.json(added, { status: 201 });
      }
      case 'PATCH people':
        this.change(id!, () => ({ displayName: body.displayName! }));
        return new Response(null, { status: 204 });
      case 'PUT people/uploads':
        this.change(id!, () => ({ uploadSims: [item!] }));
        return new Response(null, { status: 204 });
      case 'POST people/keys': {
        const key = {
          id: `new ${body.label}`,
          label: body.label!,
          createdAt: '2026-01-02',
          revokedAt: null,
        };
        this.change(id!, (current) => ({ keys: [key, ...current.keys] }));
        return Response.json({ key, secret: 'rik_shown-once' });
      }
      case 'DELETE people/keys':
        this.change(id!, (current) => ({
          keys: current.keys.map((key) =>
            key.id === item ? { ...key, revokedAt: '2026-02-03' } : key,
          ),
        }));
        return new Response(null, { status: 204 });
      default:
        throw new Error(`The fake service has no ${method} ${path}`);
    }
  }

  private change(id: string, changes: (driver: Driver) => Partial<Driver>) {
    this.drivers = this.drivers.map((current) =>
      current.id === id ? { ...current, ...changes(current) } : current,
    );
  }
}

const driver = (values: Partial<Driver>): Driver => ({
  id: 'a',
  displayName: 'Alex',
  aliases: [],
  uploadSims: [],
  keys: [],
  ...values,
});

const kevinsKey = { id: 'k1', label: 'Kevin Magnussen', createdAt: '2026-01-01', revokedAt: null };

let service: FakeService;
const realFetch = globalThis.fetch;

beforeEach(() => {
  vi.stubEnv('BASE_URL', '/admin/');
  vi.stubGlobal('isSecureContext', true);
  service = new FakeService();
  globalThis.fetch = service.fetch;
  window.location.hash = '';
});

afterEach(() => {
  vi.restoreAllMocks();
  vi.unstubAllEnvs();
  vi.unstubAllGlobals();
  cleanup();
  globalThis.fetch = realFetch;
});

const fill = (label: string, value: string) =>
  fireEvent.change(screen.getByLabelText(label), { target: { value } });
const write = (label: string, value: string) =>
  fireEvent.input(screen.getByLabelText(label), { target: { value } });
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

async function open(id: string) {
  window.location.hash = id;
  render(<App />);
  return within(await screen.findByRole('article'));
}

describe('signing in', () => {
  it('asks for the setup code when there is no admin yet', async () => {
    service.account = { userName: null, needsSetup: true };
    render(<App />);

    await screen.findByRole('heading', { name: 'Create the first admin' });
    expect(document.title).toBe('Create the first admin | Race Intelligence admin');
    await expectAccessible();
    fill('Setup code', 'ABC');
    fill('Name', 'boss');
    fill('Password', 'a long password');
    press('Create admin');

    await screen.findByRole('heading', { name: 'Drivers' });
    expect(service.calls).toContain('POST /setup');
  });

  it('asks for no password where the login would not be kept', async () => {
    vi.stubGlobal('isSecureContext', false);
    service.account = { userName: null, needsSetup: false };
    render(<App />);

    await screen.findByRole('heading', { name: 'Signing in needs HTTPS' });
    expect(screen.queryByLabelText('Password')).toBeNull();
    await expectAccessible();
  });

  it('says below a field what is wrong with it', async () => {
    service.account = { userName: null, needsSetup: true };
    render(<App />);

    await screen.findByRole('heading', { name: 'Create the first admin' });
    press('Create admin');

    const code = screen.getByLabelText('Setup code');
    expect(document.activeElement).toBe(code);
    expect(code.getAttribute('aria-invalid')).toBe('true');
    const problem = document.getElementById(code.getAttribute('aria-describedby')!)!;
    expect(problem.textContent).toBe('This cannot be empty');
    expect(service.calls).not.toContain('POST /setup');

    const password = screen.getByLabelText<HTMLInputElement>('Password');
    // jsdom only knows of text that is too short when it was typed.
    vi.spyOn(password, 'validity', 'get').mockReturnValue({ tooShort: true } as ValidityState);
    fill('Password', 'abc');
    screen.getByText('This needs at least 12 characters');

    fill('Setup code', 'ABC');
    expect(problem.textContent).toBe('');
  });

  it('says it when somebody leaves the field, but not on the way to the button', async () => {
    service.account = { userName: null, needsSetup: true };
    render(<App />);

    await screen.findByRole('heading', { name: 'Create the first admin' });
    const password = screen.getByLabelText<HTMLInputElement>('Password');
    vi.spyOn(password, 'validity', 'get').mockReturnValue({ tooShort: true } as ValidityState);
    fill('Password', 'abc');
    const leaveFor = (relatedTarget: HTMLElement) => fireEvent.blur(password, { relatedTarget });

    leaveFor(screen.getByRole('button', { name: 'Create admin' }));
    expect(password.getAttribute('aria-invalid')).toBe('false');
    leaveFor(screen.getByRole('button', { name: 'Show password' }));
    screen.getByText('This needs at least 12 characters');
  });

  it('shows the password that is typed', async () => {
    service.account = { userName: null, needsSetup: false };
    render(<App />);

    await screen.findByRole('heading', { name: 'Sign in' });
    const password = screen.getByLabelText<HTMLInputElement>('Password');
    expect(password.type).toBe('password');
    press('Show password');
    expect(password.type).toBe('text');
    press('Hide password');
    expect(password.type).toBe('password');
  });

  it('begins at the heading of the page that comes after signing in or out', async () => {
    service.account = { userName: null, needsSetup: false };
    render(<App />);

    await screen.findByRole('heading', { name: 'Sign in' });
    expect(document.activeElement).toBe(document.body);
    fill('Name', 'boss');
    fill('Password', 'secret');
    press('Sign in');
    const portal = await screen.findByRole('heading', { name: 'Race Intelligence admin' });
    expect(document.activeElement).toBe(portal);

    press('Sign out');
    const signIn = await screen.findByRole('heading', { name: 'Sign in' });
    expect(document.activeElement).toBe(signIn);
  });

  it('says why a login was refused and keeps the name', async () => {
    service.account = { userName: null, needsSetup: false };
    service.refuse = { path: '/sign-in', status: 401, detail: 'The name or password is wrong.' };
    render(<App />);

    await screen.findByRole('heading', { name: 'Sign in' });
    fill('Name', 'boss');
    fill('Password', 'nope');
    press('Sign in');

    expect((await screen.findByRole('alert')).textContent).toBe('The name or password is wrong.');
    expect(document.title).toBe('Sign in | Race Intelligence admin');
    await expectAccessible();
    expect(screen.getByLabelText<HTMLInputElement>('Name').value).toBe('boss');
  });

  it('returns to the login when the server says it has ended', async () => {
    service.refuse = { path: '/people', status: 401, detail: '' };
    render(<App />);

    await screen.findByRole('heading', { name: 'Sign in' });
  });

  it('offers another try when the server does not answer', async () => {
    globalThis.fetch = () => Promise.reject(new TypeError('Failed to fetch'));
    render(<App />);

    await screen.findByText(/The server did not answer/);
    globalThis.fetch = service.fetch;
    press('Try again');

    await screen.findByRole('heading', { name: 'Drivers' });
  });
});

describe('drivers', () => {
  it('says so when a login in front of the server has ended', async () => {
    // The browser only says it to those who ask not to be sent on. For the others the request fails.
    globalThis.fetch = (_, init) =>
      init?.redirect === 'manual'
        ? Promise.resolve({ type: 'opaqueredirect', ok: false, status: 0 } as Response)
        : Promise.reject(new TypeError('Failed to fetch'));
    render(<App />);

    await screen.findByText('Your login has ended. Reload the page to sign in again.');
  });

  it('says in the list what each driver still needs', async () => {
    service.drivers = [
      driver({ id: 'a', displayName: 'Alex' }),
      driver({ id: 'b', displayName: 'Bo', uploadSims: ['raceroom'] }),
      driver({ id: 'c', displayName: 'Chris', uploadSims: ['raceroom'], keys: [kevinsKey] }),
    ];
    render(<App />);

    await screen.findByRole('link', { name: /Alex.*Uploads are off/ });
    screen.getByRole('link', { name: /Bo.*Needs a key/ });
    screen.getByRole('link', { name: /Chris.*Can upload RaceRoom/ });
  });

  it('opens a driver as soon as they are added', async () => {
    render(<App />);

    await screen.findByText(/Add the first driver/);
    fill('New driver', 'Dana');
    press('Add driver');

    await screen.findByRole('heading', { name: 'Dana' });
  });

  it('goes back to the button after renaming', async () => {
    service.drivers = [driver({})];
    await open('a');

    press('Rename');
    expect(document.activeElement).toBe(screen.getByLabelText('Name'));
    press('Cancel');
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Rename' }));

    press('Rename');
    fill('Name', 'Sam');
    press('Save name');
    await screen.findByRole('heading', { name: 'Sam' });
    expect(document.activeElement).toBe(await screen.findByRole('button', { name: 'Rename' }));
  });

  it('leaves the keyboard where somebody has gone meanwhile', async () => {
    service.drivers = [driver({})];
    await open('a');

    press('Rename');
    fill('Name', 'Sam');
    press('Save name');
    const name = screen.getByLabelText('Name on the dashboard');
    name.focus();
    await screen.findByRole('button', { name: 'Rename' });
    expect(document.activeElement).toBe(name);
  });

  it('goes to the driver on a phone, and back to the list', async () => {
    vi.stubGlobal('innerWidth', 390);
    service.drivers = [driver({})];
    render(<App />);

    const link = await screen.findByRole('link', { name: /Alex/ });
    fireEvent.click(link);
    window.location.hash = 'a';
    const heading = await screen.findByRole('heading', { name: 'Alex' });
    expect(document.activeElement).toBe(heading);

    window.location.hash = '';
    await waitFor(() => expect(document.activeElement).toBe(link));
    vi.unstubAllGlobals();
  });

  it('turns uploading on', async () => {
    service.drivers = [driver({})];
    const panel = await open('a');

    fireEvent.click(panel.getByRole('checkbox', { name: 'RaceRoom' }));

    await waitFor(() =>
      expect(panel.getByRole<HTMLInputElement>('checkbox', { name: 'RaceRoom' }).checked).toBe(
        true,
      ),
    );
    expect(service.calls).toContain('PUT /people/a/uploads/raceroom');
  });
});

describe('collector keys', () => {
  it('shows a new key until another driver is opened', async () => {
    service.drivers = [driver({}), driver({ id: 'b', displayName: 'Bo' })];
    await open('a');

    fill('Name on the dashboard', 'Laptop');
    press('Create key');
    const key = await screen.findByRole<HTMLInputElement>('textbox', { name: 'Key' });
    expect(key.value).toBe('rik_shown-once');
    await waitFor(() =>
      expect(document.activeElement).toBe(
        screen.getByRole('heading', { name: 'New key for Laptop' }),
      ),
    );
    expect(document.title).toBe('Alex | Race Intelligence admin');
    await expectAccessible();

    window.location.hash = 'b';
    await screen.findByRole('heading', { name: 'Bo' });
    window.location.hash = 'a';
    await screen.findByRole('heading', { name: 'Alex' });
    expect(screen.queryByLabelText('Key')).toBeNull();
  });

  it('revokes only after a second click', async () => {
    service.drivers = [driver({ keys: [kevinsKey] })];
    await open('a');

    press('Revoke Kevin Magnussen');
    press('Keep key');
    expect(document.activeElement).toBe(
      screen.getByRole('button', { name: 'Revoke Kevin Magnussen' }),
    );
    press('Revoke Kevin Magnussen');
    expect(service.calls.some((call) => call.startsWith('DELETE'))).toBe(false);

    press('Revoke key');
    const revoked = await screen.findByText(/^Revoked /);
    expect(document.activeElement).toBe(revoked.closest('li'));
    expect(service.calls).toContain('DELETE /people/a/keys/k1');
  });

  it('brings the list up to date when another driver was chosen while a key was revoked', async () => {
    service.drivers = [
      driver({ uploadSims: ['raceroom'], keys: [kevinsKey] }),
      driver({ id: 'b', displayName: 'Bo' }),
    ];
    await open('a');
    press('Revoke Kevin Magnussen');

    let answer!: () => void;
    globalThis.fetch = async (...asked) => {
      await new Promise<void>((resolve) => (answer = resolve));
      return service.fetch(...asked);
    };
    press('Revoke key');
    globalThis.fetch = service.fetch;
    window.location.hash = 'b';
    await screen.findByRole('heading', { name: 'Bo' });
    answer();

    await screen.findByRole('link', { name: /Alex.*Needs a key/ });
  });

  it('goes to each new key, also when there is one already', async () => {
    service.drivers = [driver({})];
    await open('a');

    for (const label of ['Laptop', 'Rig']) {
      fill('Name on the dashboard', label);
      press('Create key');
      const heading = await screen.findByRole('heading', { name: `New key for ${label}` });
      expect(document.activeElement).toBe(heading);
      screen.getByLabelText('Name on the dashboard').focus();
    }
  });

  it('selects a new key when the browser does not let it be copied', async () => {
    service.drivers = [driver({})];
    await open('a');
    fill('Name on the dashboard', 'Laptop');
    press('Create key');

    // There is no clipboard here, as on a page without HTTPS.
    fireEvent.click(await screen.findByRole('button', { name: 'Copy key' }));

    await screen.findByText(/The text is selected/);
    const key = screen.getByRole<HTMLInputElement>('textbox', { name: 'Key' });
    expect(document.activeElement).toBe(key);
    expect([key.selectionStart, key.selectionEnd]).toEqual([0, key.value.length]);

    press('Done');
    expect(document.activeElement).toBe(screen.getByRole('region', { name: 'Collector keys' }));
  });

  it('makes the file that the collector reads', async () => {
    const saved: Blob[] = [];
    vi.spyOn(URL, 'createObjectURL').mockImplementation((blob) => {
      saved.push(blob as Blob);
      return 'blob:';
    });
    const click = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    vi.spyOn(crypto, 'randomUUID').mockReturnValue('0b6f3c1e-52a7-4f0e-9d53-6d1d8a3f7c42');
    const writeText = vi.fn<(text: string) => Promise<void>>(() => Promise.resolve());
    vi.stubGlobal('navigator', { clipboard: { writeText } });
    service.drivers = [driver({ uploadSims: ['a-game'] })];
    await open('a');
    fill('Name on the dashboard', 'Kevin Magnussen');
    press('Create key');
    await screen.findByRole('group', { name: 'Settings file for a-game' });
    await expectAccessible();

    // This page is on localhost here, which no other computer can use.
    press('Download appsettings.json for a-game');
    write('Server address', 'rip.example.com');
    press('Download appsettings.json for a-game');
    press('Copy its text');
    expect(saved).toHaveLength(0);
    expect(writeText).not.toHaveBeenCalled();
    fireEvent.blur(screen.getByLabelText('Server address'));
    screen.getByText('This is not an address, such as https://rip.example.com');

    write('Server address', 'https://rip.example.com/admin/#a');
    press('Download appsettings.json for a-game');
    press('Copy its text');

    expect((click.mock.contexts[0] as HTMLAnchorElement).download).toBe('appsettings.json');
    // The tests of the collector read this one too.
    const example = readFileSync(
      join(
        import.meta.dirname,
        '../../../../tests/RaceIntelligence.Collector.Tests/collector-settings.json',
      ),
      'utf8',
    ).replaceAll('\r\n', '\n');
    expect(await saved[0]!.text()).toBe(example);
    expect(writeText).toHaveBeenCalledExactlyOnceWith(example);
    await screen.findByText('Copied');
    write('Server address', 'https://other.example.com');
    expect(screen.queryByText('Copied')).toBeNull();
  });

  it('takes a revoked key off the page, also when the list does not answer', async () => {
    service.drivers = [driver({})];
    await open('a');
    fill('Name on the dashboard', 'Laptop');
    press('Create key');
    await screen.findByRole('heading', { name: 'New key for Laptop' });

    press('Revoke Laptop');
    globalThis.fetch = (input, init) =>
      init?.method === 'DELETE'
        ? service.fetch(input, init)
        : Promise.reject(new TypeError('Failed to fetch'));
    press('Revoke key');

    await waitFor(() =>
      expect(screen.queryByRole('heading', { name: 'New key for Laptop' })).toBeNull(),
    );
  });

  it('says how to get the file when the driver may not upload yet', async () => {
    service.drivers = [driver({})];
    await open('a');
    fill('Name on the dashboard', 'Laptop');
    press('Create key');
    await screen.findByText(/Choose a simulator under May upload/);

    const raceroom = screen.getByLabelText('RaceRoom');
    raceroom.focus();
    fireEvent.click(raceroom);

    await screen.findByRole('button', { name: 'Download appsettings.json for RaceRoom' });
    expect(document.activeElement).toBe(raceroom);
  });
});

describe('the address of the server', () => {
  it.each([
    ['https://rip.example.com/admin/', 'https://rip.example.com'],
    ['http://192.168.1.20:8080/admin/', 'http://192.168.1.20:8080'],
    ['http://localhost:8080/admin/', ''],
    ['http://race.localhost/admin/', ''],
    ['http://127.0.0.1:8080/admin/', ''],
    ['http://[::1]:8080/admin/', ''],
  ])('at %s starts as "%s"', (page, address) => {
    expect(addressFor(new URL(page))).toBe(address);
  });

  it.each([
    ['https://rip.example.com/admin/#a', 'https://rip.example.com'],
    ['http://192.168.1.20:8080', 'http://192.168.1.20:8080'],
    ['http:8080', null],
    ['localhost:8080', null],
    ['ftp://rip.example.com', null],
    ['https://', null],
    ['', null],
  ])('"%s" is %s', (address, server) => {
    expect(serverOf(address)).toBe(server);
  });
});
