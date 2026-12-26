import { expectAccessible } from '@race-intelligence/shared/testing/accessible.ts';
import { chartsOf, readPane } from '@race-intelligence/shared/layout/pane.ts';
import { simulateRace } from '@race-intelligence/shared/testing/simulatedRace.ts';
import { stubFetch, type FetchStub } from '@race-intelligence/shared/testing/stubFetch.ts';
import { act, cleanup, fireEvent, screen, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { FakeWebSocket, socket } from '../testing/fakeWebSocket';
import { renderApp } from '../testing/renderApp';

const KEY = 'layout:raceroom:live:';
const FINGER = { pointerId: 1, isPrimary: true, button: 0 };
const CARS = [{ key: 'Ada Ash', classId: 'fast', pace: 60, grid: 1 }];

const click = (name: string | RegExp, role = 'button') =>
  act(async () => screen.getByRole(role, { name }).click());
const charts = () => screen.getAllByRole('region').map((pane) => pane.getAttribute('aria-label'));
const tabs = () =>
  within(screen.getByRole('navigation', { name: 'Tabs' }))
    .getAllByRole('link')
    .map((link) => link.textContent);
const saved = (id: string) => JSON.parse(localStorage.getItem(KEY + id)!) as { pane: unknown };

/** Panes have no size here, so this is where they would be, in the order that they are read. */
function place(...boxes: [left: number, top: number, width: number, height: number][]) {
  const panes = screen.getAllByRole('region');
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    const [left, top, width, height] = boxes[panes.indexOf(this as HTMLElement)] ?? [0, 0, 0, 0];
    return new DOMRect(left, top, width, height);
  });
}

describe('the layout of the live screen', () => {
  let reads: FetchStub;

  beforeEach(() => {
    localStorage.clear();
    FakeWebSocket.instances = [];
    vi.stubGlobal('WebSocket', FakeWebSocket);
    vi.stubGlobal('innerWidth', 1920);
    HTMLElement.prototype.setPointerCapture = () => undefined;
    HTMLDialogElement.prototype.showModal = function () {
      this.open = true;
    };
    reads = stubFetch({ '/api/v1/sessions': { body: { sessions: [] } } });
  });

  afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
    reads.restore();
  });

  const open = async (path = '/rooms/room') => {
    const app = await renderApp(path);
    await act(async () => {
      socket().deliver({
        type: 'roomList',
        rooms: [
          {
            roomId: 'room',
            gameKey: 'raceroom',
            trackName: 'Spa',
            layoutName: 'Grand Prix',
            sessionType: 2,
            driverCount: 1,
            isReplay: false,
            recordingIds: [],
            publishers: [],
            lastUpdatedAtUtc: '2026-01-01T12:00:00Z',
          },
        ],
      });
      socket().deliver([...simulateRace({ cars: CARS, until: 5 })].at(-1)!.snapshot);
    });
    return app;
  };

  /** A tab with these beside each other. */
  const mine = async (...ids: string[]) => {
    localStorage.setItem(
      `${KEY}mine`,
      JSON.stringify({
        version: 1,
        name: 'Mine',
        order: 5,
        pane: { split: 'row', parts: ids.map((chart) => ({ size: 1, pane: { chart } })) },
      }),
    );
    return open('/rooms/room?tab=mine');
  };

  it('has nothing to change it with until Edit', async () => {
    await open();
    expect(charts()).toEqual([
      'Timing',
      'Key figures',
      'Lap in progress',
      'Gaps',
      'Pedals',
      'Circle of Doom',
      'Laps',
    ]);
    expect(screen.queryAllByRole('separator')).toEqual([]);
    expect(screen.queryByRole('button', { name: /^Move/ })).toBeNull();

    await click('Edit');
    expect(screen.getAllByRole('separator')).toHaveLength(6);
    await expectAccessible();
    await click('Done');
    expect(screen.queryAllByRole('separator')).toEqual([]);
    expect(localStorage).toHaveLength(0);
  });

  it('has nothing wrong for a screen reader on any tab', async () => {
    await open();
    for (const name of tabs()) {
      await click(name, 'link');
      await expectAccessible();
    }
  });

  it('says in a pane why there is nothing to show', async () => {
    await open();
    expect(screen.getByRole('region', { name: 'Lap in progress' }).textContent).toBe(
      'Lap in progress Needs a driver with a collector',
    );
  });

  it('is arranged from the list of charts, saved at once, and undone', async () => {
    await mine('timing', 'gaps');
    await click('Edit');
    await click('Add a chart below: Gaps');
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'brake, last' } });
    expect(screen.getByRole('dialog').querySelectorAll('section button')).toHaveLength(1);
    await expectAccessible();
    await click(/^Brake, last/);
    expect(charts()).toEqual(['Timing', 'Gaps', 'Brake, last 10 s']);
    expect(document.activeElement?.getAttribute('aria-label')).toBe('Move Brake, last 10 s');

    await click('Show another chart here: Timing');
    await click(/^Laps ?Every/);
    await click('Remove: Gaps');
    expect(charts()).toEqual(['Laps', 'Brake, last 10 s']);

    cleanup();
    await open('/rooms/room?tab=mine');
    expect(charts()).toEqual(['Laps', 'Brake, last 10 s']);

    await click('Edit');
    await click('Remove: Laps');
    await click('Remove: Brake, last 10 s');
    expect(screen.getByRole('button', { name: 'Add a chart' })).toBeTruthy();
    await click('Undo');
    await click('Undo');
    expect(charts()).toEqual(['Laps', 'Brake, last 10 s']);
    expect(screen.getByRole('button', { name: 'Undo' }).getAttribute('aria-disabled')).toBe('true');
  });

  it('shows what was chosen in each chart, also after the page was opened again', async () => {
    await mine('best-sectors', 'best-sectors');
    const heads = () =>
      screen.getAllByRole('table').map((table) =>
        within(table)
          .getAllByRole('columnheader')
          .map(({ textContent }) => textContent)
          .join(' '),
      );
    const usual = 'Driver S1 S2 S3 Together Best lap';
    expect(heads()).toEqual([usual, usual]);

    await click('Edit');
    const [, second] = screen.getAllByRole('button', { name: /^Choose what to show/ });
    await act(async () => second!.click());
    const box = (name: string) => screen.getByRole<HTMLInputElement>('checkbox', { name });
    expect(box('Driver').disabled).toBe(true);
    await act(async () => box('Sector 1').click());
    await act(async () => box('Sector 3').click());
    expect(heads()).toEqual([usual, 'Driver S2 Together Best lap']);

    // The button goes up with its row, and keeps the keyboard for the next step.
    await click('Move up: Best lap');
    expect(document.activeElement?.getAttribute('aria-label')).toBe('Move up: Best lap');
    expect(screen.getAllByRole('status').map((it) => it.textContent)).toContain('Best lap, 3 of 4');
    await click('Move up: Best lap');
    await click('Move up: Best lap');
    await click('Move up: Best lap');
    expect(heads()[1]).toBe('Best lap Driver S2 Together');
    expect(saved('mine').pane).toMatchObject({
      parts: [
        { pane: { chart: 'best-sectors' } },
        { pane: { chart: 'best-sectors', show: ['best', 'driver', 's2', 'together'] } },
      ],
    });

    cleanup();
    await open('/rooms/room?tab=mine');
    expect(heads()).toEqual([usual, 'Best lap Driver S2 Together']);

    await click('Edit');
    const [, again] = screen.getAllByRole('button', { name: /^Choose what to show/ });
    await act(async () => again!.click());
    await click('Back to the original');
    expect(heads()).toEqual([usual, usual]);
    // The button is still there for the keyboard.
    screen.getByRole('button', { name: 'Back to the original' }).focus();
    expect(document.activeElement?.textContent).toBe('Back to the original');
    expect(localStorage.getItem(`${KEY}mine`)).not.toContain('show');
    await click('Undo');
    expect(heads()[1]).toBe('Best lap Driver S2 Together');
  });

  it('keeps what a newer version has put in a chart', async () => {
    localStorage.setItem(
      `${KEY}mine`,
      JSON.stringify({
        version: 1,
        name: 'Mine',
        order: 5,
        pane: { chart: 'best-sectors', show: ['driver', 's9', 'best', 's1'] },
      }),
    );
    await open('/rooms/room?tab=mine');
    await click('Edit');
    await click('Choose what to show: Best sectors');
    await click('Move up: Sector 1');
    expect(saved('mine').pane).toEqual({
      chart: 'best-sectors',
      show: ['driver', 's1', 'best', 's9'],
    });
  });

  it('never changes another chart than the one that was opened', async () => {
    await mine('best-sectors', 'best-sectors');
    await click('Edit');
    const [first] = screen.getAllByRole('button', { name: /^Choose what to show/ });
    await act(async () => first!.click());
    expect(screen.getByRole('dialog')).toBeTruthy();

    // Another window puts something else there, of the same kind.
    const key = `${KEY}mine`;
    const now = JSON.parse(localStorage.getItem(key)!) as { pane: { parts: { pane: object }[] } };
    now.pane.parts[0]!.pane = { chart: 'best-sectors', show: ['driver', 's2'] };
    const newValue = JSON.stringify(now);
    localStorage.setItem(key, newValue);
    await act(async () => {
      window.dispatchEvent(new StorageEvent('storage', { key, newValue }));
    });
    expect(screen.getAllByRole('columnheader', { name: 'S2' })).toHaveLength(2);
    expect(screen.getAllByRole('columnheader', { name: 'S1' })).toHaveLength(1);
    expect(screen.queryByRole('dialog')).toBeNull();
  });

  describe('that comes from somewhere else', () => {
    const answer = (pane: object) =>
      `Here it is:\n\`\`\`json\n${JSON.stringify({ tabs: [{ name: 'From an AI', pane }] })}\n\`\`\``;
    const paste = (value: string) =>
      act(async () =>
        fireEvent.change(screen.getByRole('textbox', { name: /^Paste/ }), { target: { value } }),
      );
    const dialog = () => screen.queryByRole('dialog', { name: 'Share or import' });
    const tabName = () =>
      screen.getByRole<HTMLInputElement>('textbox', { name: 'Name of the tab' }).value;

    beforeEach(() => {
      HTMLDialogElement.prototype.close = function () {
        this.dispatchEvent(new Event('close'));
      };
    });

    it('is copied for an AI, and its answer becomes a tab that Cancel takes back', async () => {
      const writeText = vi.fn(async (_text: string) => undefined);
      vi.stubGlobal(
        'navigator',
        Object.assign(Object.create(navigator), { clipboard: { writeText } }),
      );
      const { router } = await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      await click('Copy for an AI');
      expect(screen.getByText('Copied')).toBeTruthy();
      const [text] = writeText.mock.calls[0]!;
      expect(text).toContain('`circle-of-doom`');
      expect(text).toContain('"name": "Mine"');
      expect(text).not.toContain('Ada Ash');

      await paste(answer({ chart: 'engine', show: ['turbo'] }));
      expect(within(dialog()!).getByRole('figure').textContent).toBe('From an AIEngineTurbo');
      await click('Add as a new tab');
      expect(dialog()).toBeNull();
      expect(tabName()).toBe('From an AI');
      expect(charts()).toEqual(['Engine']);
      expect(router.state.location.search).not.toEqual({ tab: 'mine' });

      await click('Cancel');
      expect(tabs()).not.toContain('From an AI');
      expect(charts()).toEqual(['Timing', 'Gaps']);
    });

    it('can take the place of the one on screen, which keeps its name', async () => {
      await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      await paste(answer({ chart: 'fuel' }));
      await click('Replace the charts in Mine');
      expect(charts()).toEqual(['Fuel']);
      expect(tabName()).toBe('Mine');
      await click('Undo');
      expect(charts()).toEqual(['Timing', 'Gaps']);
    });

    it('is not used when it is wrong, and says why in words for the AI', async () => {
      await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      await paste(answer({ chart: 'engin' }));
      expect(dialog()!.textContent).toContain(
        'tabs[0].pane: there is no chart "engin". Did you mean "engine"?',
      );
      expect(screen.queryByRole('button', { name: /^(Add as|Replace the charts)/ })).toBeNull();

      // Over plain HTTP there is no clipboard, so the text can be copied by hand.
      await click('Copy this for the AI');
      const [byHand] = screen.getAllByRole<HTMLTextAreaElement>('textbox', { name: /Ctrl\+C/ });
      expect(byHand!.value).toContain('Did you mean "engine"?');
      expect(document.activeElement).toBe(byHand);
      expect(byHand!.selectionEnd).toBe(byHand!.value.length);
    });

    it('can be opened from a file', async () => {
      await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      const file = new File([answer({ chart: 'fuel' })], 'layout.json');
      await act(async () =>
        fireEvent.change(screen.getByLabelText('Open a file'), { target: { files: [file] } }),
      );
      const add = await screen.findByRole('button', { name: 'Add as a new tab' });
      // The way on is above the button that opened it.
      const result = document.querySelector('.share__result')!;
      expect(result.contains(add)).toBe(true);
      expect(document.activeElement).toBe(result);
      expect(result.querySelector('[role=status]')!.textContent).toContain(
        'One tab is ready to be used.',
      );

      // The same one again, and one that says nothing.
      const open = (files: readonly File[]) => {
        screen.getByLabelText('Open a file').focus();
        fireEvent.change(screen.getByLabelText('Open a file'), { target: { files } });
      };
      open([file]);
      await vi.waitFor(() => expect(document.activeElement).toBe(result));
      open([new File([''], 'empty.json')]);
      await screen.findByText('There is nothing in this file.');
      await vi.waitFor(() => expect(document.activeElement).toBe(result));
    });

    it('is undone at once when it is several tabs, and leads back to the one before', async () => {
      const { router } = await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      const both = [
        { name: 'One', pane: { chart: 'fuel' } },
        { name: 'Two', pane: { chart: 'engine' } },
      ];
      await paste(JSON.stringify({ tabs: both }));
      expect(screen.queryByRole('button', { name: /^Replace the charts/ })).toBeNull();
      await click('Add 2 new tabs');
      expect(charts()).toEqual(['Fuel']);

      await click('Undo');
      expect(tabs()).toEqual(['Race', 'Progress', 'Car', 'Pit board']);
      expect(tabName()).toBe('Mine');
      expect(router.state.location.search).toEqual({ tab: 'mine' });
      expect(charts()).toEqual(['Timing', 'Gaps']);
    });

    it('is shown first as it will be, with the parts that are always there', async () => {
      await mine('timing', 'gaps');
      await click('Edit');
      await click('Share or import');
      await paste(answer({ chart: 'timing', show: ['interval'] }));
      expect(within(dialog()!).getByRole('figure').textContent).toBe(
        'From an AITimingDriver, Interval',
      );
    });
  });

  it('always leaves something in a chart', async () => {
    await mine('board-warnings', 'gaps');
    await click('Edit');
    await click('Choose what to show: Flags and warnings');
    const boxes = () => screen.getAllByRole<HTMLInputElement>('checkbox');
    for (let i = boxes().length - 1; i > 0; i--) {
      await act(async () => boxes()[i]!.click());
    }
    expect(boxes().map(({ checked }) => checked)).toEqual([
      true,
      ...boxes()
        .slice(1)
        .map(() => false),
    ]);
    expect(boxes()[0]!.disabled).toBe(true);
    // These are always in the same order.
    expect(screen.queryByRole('button', { name: /^Move (up|down)/ })).toBeNull();
  });

  it('can be cancelled, also when that takes the tab on screen away', async () => {
    const { router } = await mine('timing', 'gaps');
    await click('Edit');
    await click('Remove: Gaps');
    fireEvent.change(screen.getByRole('textbox'), { target: { value: 'Other' } });
    fireEvent.blur(screen.getByRole('textbox'));
    await click('Add a tab');
    expect(tabs()).toHaveLength(5);
    await click('Cancel');

    expect(charts()).toEqual(['Timing', 'Gaps']);
    expect(tabs()).toEqual(['Race', 'Progress', 'Car', 'Pit board', 'Mine']);
    expect(router.state.location.search).toEqual({ tab: 'mine' });
    expect(screen.getByRole('button', { name: 'Edit' })).toBeTruthy();

    // Undo has already taken the tab in the address away.
    await click('Add a tab');
    await click('Undo');
    await click('Cancel');
    expect(router.state.location.search).toEqual({ tab: 'mine' });

    // A new tab begins Edit by itself, and that can be cancelled too.
    await click('Add a tab');
    await click('Cancel');
    expect(tabs()).toHaveLength(5);
    expect(charts()).toEqual(['Timing', 'Gaps']);
  });

  it('is arranged by keyboard', async () => {
    await mine('timing', 'gaps', 'laps-driven');
    await click('Edit');
    place([0, 0, 100, 100], [100, 0, 100, 100], [200, 0, 100, 100]);
    const grip = screen.getByRole('button', { name: 'Move Timing' });
    grip.focus();
    fireEvent.keyDown(grip, { key: 'ArrowUp' });
    expect(charts()).toEqual(['Timing', 'Gaps', 'Laps']);
    fireEvent.keyDown(grip, { key: 'ArrowRight' });
    expect(charts()).toEqual(['Gaps', 'Timing', 'Laps']);
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Move Timing' }));

    fireEvent.keyDown(screen.getByRole('button', { name: 'Move Timing' }), {
      key: 'ArrowDown',
      shiftKey: true,
    });
    expect(saved('mine').pane).toMatchObject({
      parts: [
        { pane: { parts: [{ pane: { chart: 'gaps' } }, { pane: { chart: 'timing' } }] } },
        {},
      ],
    });
    expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Move Timing' }));
  });

  it('gives a line to the arrow keys, and stops at the least size of a chart', async () => {
    await mine('timing', 'gaps');
    await click('Edit');
    vi.spyOn(Element.prototype, 'getBoundingClientRect').mockReturnValue(
      new DOMRect(0, 0, 500, 500),
    );
    for (const part of document.querySelectorAll<HTMLElement>('.split__part')) {
      part.style.minWidth = '460px';
    }

    const line = screen.getByRole('separator', { name: 'Between Timing and Gaps' });
    fireEvent.keyDown(line, { key: 'ArrowUp' });
    expect(line.getAttribute('aria-valuenow')).toBe('50');
    fireEvent.keyDown(line, { key: 'ArrowLeft' });
    // 24 of the 1000 pixels.
    expect(saved('mine').pane).toMatchObject({ parts: [{ size: 0.476 }, { size: 0.524 }] });

    for (const part of document.querySelectorAll<HTMLElement>('.split__part')) {
      part.style.minWidth = '490px';
    }
    fireEvent.keyDown(line, { key: 'ArrowRight' });
    expect(saved('mine').pane).toMatchObject({ parts: [{ size: 0.51 }, { size: 0.49 }] });
  });

  it('is arranged by dragging', async () => {
    await mine('timing', 'gaps', 'laps-driven');
    await click('Edit');
    place([0, 0, 100, 100], [100, 0, 100, 100], [200, 0, 100, 100]);
    const drop = (from: string, to: string, clientX: number, clientY: number) => {
      const target = screen.getByRole('region', { name: to });
      document.elementFromPoint = () => target;
      const grip = screen.getByRole('button', { name: `Move ${from}` });
      fireEvent.pointerDown(grip, { ...FINGER, clientX: 50, clientY: 5 });
      fireEvent.pointerMove(grip, { ...FINGER, clientX, clientY });
      expect(target.dataset.drop).toBeDefined();
      fireEvent.pointerUp(grip, { ...FINGER, clientX, clientY });
      // The browser says that it was pressed too.
      fireEvent.click(grip);
      expect(screen.queryByRole('button', { name: /^Change places/ })).toBeNull();
    };

    drop('Timing', 'Laps', 250, 50);
    expect(charts()).toEqual(['Laps', 'Gaps', 'Timing']);
    place([0, 0, 100, 100], [100, 0, 100, 100], [200, 0, 100, 100]);
    drop('Laps', 'Timing', 250, 95);
    expect(charts()).toEqual(['Gaps', 'Timing', 'Laps']);
    expect(saved('mine').pane).toMatchObject({
      split: 'row',
      parts: [{}, { pane: { split: 'column' } }],
    });
  });

  it('is arranged by pressing a chart and then its place', async () => {
    await mine('timing', 'gaps', 'laps-driven');
    await click('Edit');
    place([0, 0, 100, 100], [100, 0, 100, 100], [200, 0, 100, 100]);
    const grip = () => screen.getByRole('button', { name: 'Move Timing' });
    fireEvent.keyDown(grip(), { key: 'Enter' });
    expect(grip().getAttribute('aria-pressed')).toBe('true');
    await expectAccessible();

    fireEvent.keyDown(grip(), { key: 'Escape' });
    expect(grip().getAttribute('aria-pressed')).toBe('false');
    expect(screen.queryByRole('button', { name: /^Change places/ })).toBeNull();
    expect(document.activeElement).toBe(grip());

    // Once, and not as often as the key repeats.
    fireEvent.keyDown(grip(), { key: 'Enter' });
    fireEvent.keyDown(grip(), { key: 'Enter', repeat: true });
    expect(grip().getAttribute('aria-pressed')).toBe('true');
    // It is let go when Edit ends.
    await click('Done');
    await click('Edit');
    expect(grip().getAttribute('aria-pressed')).toBe('false');

    // With a finger there is no way to drag for everybody, but there is always a press.
    fireEvent.click(grip());
    fireEvent.click(screen.getByRole('button', { name: 'Change places with Laps' }));
    expect(charts()).toEqual(['Laps', 'Gaps', 'Timing']);
    expect(document.activeElement).toBe(grip());
    expect(await screen.findByText('Timing and Laps have changed places')).toBeDefined();
  });

  it('leaves the shortcuts of the browser alone', async () => {
    await mine('timing', 'gaps');
    await click('Edit');
    place([0, 0, 100, 100], [100, 0, 100, 100]);
    const grip = screen.getByRole('button', { name: 'Move Timing' });
    expect(fireEvent.keyDown(grip, { key: 'ArrowRight', altKey: true })).toBe(true);
    const line = screen.getByRole('separator');
    expect(fireEvent.keyDown(line, { key: 'ArrowRight', altKey: true })).toBe(true);
    expect(charts()).toEqual(['Timing', 'Gaps']);
  });

  it('never leaves the keyboard without a place to go on from', async () => {
    await mine('timing', 'gaps');
    const focused = () =>
      document.activeElement!.getAttribute('aria-label') ?? document.activeElement!.textContent;
    const press = async (name: string) => {
      screen.getByRole('button', { name }).focus();
      await click(name);
      return focused();
    };
    expect(await press('Edit')).toBe('Done');
    expect(await press('Remove: Timing')).toBe('Move Gaps');
    expect(await press('Remove: Gaps')).toBe('Add a chart');
    await click('Undo');
    expect(await press('Undo')).toBe('Undo');
    expect(screen.getByRole('button', { name: 'Undo' }).getAttribute('aria-disabled')).toBe('true');
    expect(await press('Copy')).toBe('Copy');
    const shown = () =>
      `The tab ${screen.getByRole<HTMLInputElement>('textbox', { name: 'Name of the tab' }).value}`;
    expect(await press('Delete')).toBe(shown());
    await click('Car', 'link');
    expect(await press('Delete')).toBe(shown());
    expect(shown()).not.toBe('The tab Car');
    expect(await press('Bring back Car')).toBe('The tab Car');
    expect(await press('Cancel')).toBe('Edit');
  });

  it('has tabs, and the address says which one', async () => {
    const { router } = await open();
    await click('Add a tab');
    expect(screen.getByRole('textbox', { name: 'Name of the tab' })).toHaveProperty(
      'value',
      'New tab',
    );
    const id = (router.state.location.search as { tab: string }).tab;
    fireEvent.change(screen.getByRole('textbox'), { target: { value: ' Fuel ' } });
    fireEvent.blur(screen.getByRole('textbox'));
    await click('Add a chart');
    await click(/^Key figures/);
    await click('Move left');
    await click('Done');
    expect(tabs()).toEqual(['Race', 'Progress', 'Car', 'Fuel', 'Pit board']);
    expect(charts()).toEqual(['Key figures']);

    await click('Race', 'link');
    expect(charts()).toHaveLength(7);
    cleanup();
    await open(`/rooms/room?tab=${id}`);
    expect(charts()).toEqual(['Key figures']);

    await click('Edit');
    await click('Copy');
    await click('Delete');
    await click('Delete');
    await click('Race', 'link');
    await click('Delete');
    await click('Delete');
    await click('Delete');
    expect(screen.getByRole('textbox')).toHaveProperty('value', 'Fuel');
    expect(screen.getByRole('button', { name: 'Delete' }).getAttribute('aria-disabled')).toBe(
      'true',
    );
    await click('Bring back Race');
    await click('Done');
    expect(tabs()).toEqual(['Race', 'Fuel']);
  });

  it('stays on the same tab when that is moved, also without one in the address', async () => {
    localStorage.setItem(
      `${KEY}mine`,
      JSON.stringify({ version: 1, name: 'Mine', order: 5, pane: null }),
    );
    await open();
    await click('Edit');
    await click('Move right');
    expect(screen.getByRole('textbox')).toHaveProperty('value', 'Race');
    expect(charts()).toHaveLength(7);
  });

  it('opens on a tab that this browser has, when an address is about another one', async () => {
    await open('/rooms/room?tab=of-a-friend');
    expect(charts()).toHaveLength(7);
  });

  it('keeps a chart that this version does not know, and says so', async () => {
    await mine('timing', 'from-the-future');
    expect(screen.getByRole('region', { name: 'from-the-future' }).textContent).toMatch(
      /no such chart/,
    );
    await click('Edit');
    await click('Remove: Timing');
    expect(chartsOf(readPane(saved('mine').pane))).toEqual([{ chart: 'from-the-future' }]);
  });

  it('puts the charts below each other on a phone, and has no Edit there', async () => {
    vi.stubGlobal('innerWidth', 390);
    await mine('figures', 'timing');
    expect(screen.getByRole('table')).toBeTruthy();
    expect(screen.getByText('Position')).toBeTruthy();
    expect(screen.queryByRole('button', { name: 'Edit' })).toBeNull();
    expect(screen.queryByRole('button', { name: 'Add a tab' })).toBeNull();

    // The tab that comes with the dashboard has an order of its own there.
    await click('Race', 'link');
    expect(screen.getByRole('table').className).toMatch(/^timing /);
    await click('Driver');
    expect(screen.getByRole('listbox', { name: /After a stop|The field/ })).toBeTruthy();
    expect(screen.queryByRole('table')).toBeNull();
  });
});
