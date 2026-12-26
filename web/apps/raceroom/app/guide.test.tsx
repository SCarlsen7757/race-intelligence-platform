import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { liveCharts } from '@race-intelligence/shared/race/charts.tsx';
import { sampledCharts } from '@race-intelligence/shared/compare/sampledCharts.tsx';
import { guidePages, START } from '@race-intelligence/shared/guide/pages.tsx';
import { pageOf } from '@race-intelligence/shared/guide/page.ts';
import { searchPages } from '@race-intelligence/shared/guide/search.ts';
import { stubFetch, type FetchStub } from '@race-intelligence/shared/testing/stubFetch.ts';
import { STORED_CHARTS } from '@race-intelligence/shared/stored/charts.tsx';
import { testSim } from '@race-intelligence/shared/testing/testSim.ts';
import { act, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { RACEROOM } from './sim';
import { RACEROOM_BASE } from './simBase';
import { FakeWebSocket } from './testing/fakeWebSocket';
import { renderApp } from './testing/renderApp';

describe.each([
  ['RaceRoom', RACEROOM],
  ['a simulator that records nothing', testSim()],
])('the pages of the guide, for %s', (_name, sim) => {
  const pages = guidePages(sim);
  const ids = pages.map(({ id }) => id);

  it('have an address each', () => {
    expect(new Set(ids).size).toBe(ids.length);
  });

  it('only lead to each other', () => {
    for (const { id, sections, see = [] } of pages) {
      const links = [
        ...see,
        ...sections.flatMap(({ terms = [] }) => terms.flatMap(({ page }) => page ?? [])),
      ];
      expect(
        links.filter((link) => !ids.includes(link)),
        `from ${id}`,
      ).toEqual([]);
      expect(see, `from ${id} to itself`).not.toContain(id);
    }
  });

  it('can all be reached from the first one', () => {
    const reached = new Set([START]);
    for (const id of reached) {
      const { sections, see = [] } = pages.find((page) => page.id === id)!;
      const terms = sections.flatMap((section) => section.terms ?? []);
      [...see, ...terms.flatMap(({ page }) => page ?? [])].forEach((next) => reached.add(next));
    }
    expect(ids.filter((id) => !reached.has(id))).toEqual([]);
  });

  it('are there for every chart', () => {
    const wanted = [
      ...liveCharts(sim).map((chart) => pageOf('live', chart)),
      ...[...STORED_CHARTS, ...sampledCharts(sim), ...sim.stored.charts].map((chart) =>
        pageOf('stored', chart),
      ),
    ];
    expect(wanted.filter((page) => !ids.includes(page))).toEqual([]);
  });

  it('say what a chart needs whenever it can have nothing to show', () => {
    const charts = [...liveCharts(sim), ...STORED_CHARTS, ...sim.stored.charts];
    expect(
      charts.filter(({ missing, needs }) => missing !== undefined && needs === undefined),
    ).toEqual([]);
  });

  it('say each thing once', () => {
    for (const { id, sections } of pages) {
      for (const { terms = [] } of sections) {
        const names = terms.map(({ name }) => name);
        expect(new Set(names).size, id).toBe(names.length);
      }
    }
  });
});

describe('the search in the guide', () => {
  const pages = guidePages(RACEROOM);
  const titles = (text: string) => searchPages(pages, text).map(({ page }) => page.title);

  it('finds what a page is about before what it only mentions', () => {
    expect(titles('circle')[0]).toBe('Circle of Doom');
    expect(titles('FUEL')[0]).toBe('Fuel');
    expect(titles('nothing like it')).toEqual([]);
    expect(titles('  ')).toEqual([]);
  });

  it('finds the page with that very name first, and what is measured in a unit', () => {
    for (const title of pages.map((page) => page.title)) {
      expect(titles(title)[0]).toBe(title);
    }
    expect(titles('rpm')).toContain('Traces');
  });

  it('finds a part of a chart, and says which', () => {
    const { page, term } = searchPages(pages, 'turbo')[0]!;
    expect([page.title, term?.name]).toEqual(['Engine', 'Turbo']);
  });
});

describe('the guide', () => {
  let reads: FetchStub;

  beforeEach(() => {
    localStorage.clear();
    FakeWebSocket.instances = [];
    vi.stubGlobal('WebSocket', FakeWebSocket);
    reads = stubFetch({ '/api/v1/sessions': { body: { sessions: [] } } });
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    reads.restore();
  });

  const click = (name: string | RegExp, role = 'button') =>
    act(async () => fireEvent.click(screen.getByRole(role, { name })));
  const title = () => screen.getAllByRole('heading', { level: 2 })[0]!.textContent;

  it('opens over the screen, and its links stay there', async () => {
    const { router } = await renderApp('/');
    const opener = screen.getByRole('button', { name: 'Guide' });
    opener.focus();
    await click('Guide');
    // It is a file of its own, which has to come first.
    await screen.findByRole('dialog', { name: 'Guide' });
    const panel = () => screen.queryByRole('dialog', { name: 'Guide' });
    await expectAccessible();
    const inside = within(panel()!);
    expect(document.activeElement?.textContent).toBe('Sessions and replay');
    expect(inside.getByRole('link', { name: 'Open the guide' }).getAttribute('href')).toBe(
      '/guide/sessions',
    );

    // With a key held down the browser may follow the link, which then must not be here.
    expect(inside.getByRole('link', { name: 'Live now' }).getAttribute('target')).toBe('_blank');
    await act(async () => fireEvent.click(inside.getByRole('link', { name: 'Live now' })));
    expect(document.activeElement?.textContent).toBe('Watch a session live');
    expect(router.state.location.pathname).toBe('/');
    await act(async () => fireEvent.click(inside.getByRole('button', { name: 'Back' })));
    expect(document.activeElement?.textContent).toBe('Sessions and replay');
    expect(inside.queryByRole('button', { name: 'Back' })).toBeNull();

    fireEvent.keyDown(document.activeElement!, { key: 'Escape' });
    expect(panel()).toBeNull();
    expect(document.activeElement).toBe(opener);
  });

  it('leaves the page as it is when it cannot be loaded, and tries again', async () => {
    const load = vi.spyOn(RACEROOM_BASE, 'loadGuidePanel').mockRejectedValue(new Error('offline'));
    await renderApp('/');
    await click('Guide');
    expect(screen.queryByRole('dialog')).toBeNull();
    screen.getByRole('heading', { name: 'Sessions' });
    expect(screen.getByRole('link', { name: 'Open it in a new tab' }).getAttribute('href')).toBe(
      '/guide/sessions',
    );

    load.mockRestore();
    await click('Guide');
    await screen.findByRole('dialog', { name: 'Guide' });
    expect(screen.queryByRole('link', { name: 'Open it in a new tab' })).toBeNull();
  });

  it('does not take the focus from somebody who has gone on before it came', async () => {
    let come!: () => void;
    const { loadGuidePanel } = RACEROOM_BASE;
    const load = vi.spyOn(RACEROOM_BASE, 'loadGuidePanel').mockImplementation(async () => {
      await new Promise<void>((resolve) => (come = resolve));
      return loadGuidePanel();
    });
    await renderApp('/');
    const button = screen.getByRole('button', { name: 'Guide' });
    button.focus();
    await click('Guide');
    const heading = screen.getByRole('heading', { name: 'Sessions' });
    heading.focus();
    await act(async () => come());

    expect(screen.queryByRole('dialog')).toBeNull();
    expect(document.activeElement).toBe(heading);
    load.mockRestore();
  });

  it('covers a phone, so that nothing behind it can be reached', async () => {
    const showModal = vi.fn(function (this: HTMLDialogElement) {
      this.open = true;
    });
    HTMLDialogElement.prototype.showModal = showModal;
    const close = vi.fn();
    HTMLDialogElement.prototype.close = close;
    vi.stubGlobal('innerWidth', 390);
    await renderApp('/');
    await click('Guide');
    await screen.findByRole('dialog');
    expect(showModal).toHaveBeenCalledOnce();
    // Escape and the gesture for going back close a dialog without a key being pressed.
    const panel = screen.getByRole<HTMLDialogElement>('dialog');
    panel.open = false;
    fireEvent(panel, new Event('close'));
    expect(screen.queryByRole('dialog')).toBeNull();
    // Without it the keyboard would not go back to the button.
    expect(close).toHaveBeenCalledOnce();
  });

  it('has an address for each page, and says when there is none', async () => {
    const { router } = await renderApp('/guide');
    expect(title()).toBe('Start here');
    await expectAccessible();
    await click('Watch a race', 'link');
    expect(router.state.location.pathname).toBe('/guide/live');
    expect(document.activeElement?.textContent).toBe('Watch a session live');
    expect(
      within(screen.getByRole('navigation', { name: 'Pages' }))
        .getAllByRole('link', { current: 'page' })
        .map((link) => link.textContent),
    ).toEqual(['Watch a session live']);

    await act(async () => router.history.push('/guide/gone'));
    expect(title()).toBe('There is no such page');
    await act(async () =>
      within(screen.getByRole('navigation', { name: 'See also' }))
        .getByRole('link', { name: 'Start here' })
        .click(),
    );
    expect(router.state.location.pathname).toBe(`/guide/${START}`);
    expect(document.activeElement?.textContent).toBe('Start here');
  });

  it('goes to the first page that was found with Enter', async () => {
    const { router } = await renderApp('/guide');
    const search = screen.getByRole('searchbox');
    fireEvent.change(search, { target: { value: 'turbo' } });
    expect(screen.getByRole('status').textContent).toMatch(/^\d+ pages$/);
    expect(screen.getByRole('link', { name: 'EngineThe car, live: Turbo' })).toBeTruthy();
    await act(async () => fireEvent.submit(search));
    expect(router.state.location.pathname).toBe('/guide/live-engine');

    fireEvent.change(search, { target: { value: 'nothing like it' } });
    expect(screen.getByRole('status').textContent).toBe('No page has these words');
  });
});
