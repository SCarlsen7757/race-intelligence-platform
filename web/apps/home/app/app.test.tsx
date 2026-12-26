import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { App } from './App';

function answer(...answers: (() => Response)[]) {
  const asked = vi.fn((_address: string, _init: RequestInit) =>
    Promise.resolve(answers.shift()!()),
  );
  vi.stubGlobal('fetch', asked);
  return asked;
}

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

describe('the landing page', () => {
  it('leads to the dashboard of every simulator', async () => {
    const asked = answer(() =>
      Response.json([
        { key: 'another', name: 'Another simulator' },
        { key: 'raceroom', name: 'RaceRoom' },
      ]),
    );
    render(<App />);

    const links = await screen.findAllByRole('link');
    expect(links.map((link) => [link.textContent, link.getAttribute('href')])).toEqual([
      ['Another simulator', '/another/'],
      ['RaceRoom', '/raceroom/'],
    ]);
    expect(asked).toHaveBeenCalledExactlyOnceWith('/sims', expect.anything());
    expect(document.title).toBe('Race Intelligence');
    await expectAccessible();
  });

  it('says that there are none', async () => {
    answer(() => Response.json([]));
    render(<App />);

    await screen.findByText('This server has no simulators.');
    expect(screen.queryByRole('list')).toBeNull();
    await expectAccessible();
  });

  it('can be tried again when the server does not answer', async () => {
    answer(
      () => Response.json([{ key: 'raceroom', name: 'RaceRoom' }], { status: 502 }),
      () => {
        throw new TypeError('Failed to fetch');
      },
      () => Response.json([{ key: 'raceroom', name: 'RaceRoom' }]),
    );
    render(<App />);

    fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
    expect(document.activeElement).toBe(screen.getByRole('main'));
    fireEvent.click(await screen.findByRole('button', { name: 'Try again' }));
    await screen.findByRole('link', { name: 'RaceRoom' });
    expect(screen.getByRole('status').textContent).toBe('');
  });
});
