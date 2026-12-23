import { describe, expect, it } from 'vitest';
import { testSim } from '../testing/testSim';
import { definePanels, isDriverWidget, panelsFor, type SimPanelDeclaration } from './catalogue';

const panel = (id: string, requires: string[]): SimPanelDeclaration => ({
  id,
  title: id,
  scope: 'driver',
  requires,
  component: () => null,
  defaultSize: { w: 4, h: 6 },
});

const roomPanel = (id: string): SimPanelDeclaration => ({
  id,
  title: id,
  scope: 'room',
  requires: [],
  component: () => null,
  defaultSize: { w: 6, h: 8 },
});

const simWith = (panels: SimPanelDeclaration[]) => testSim({ panels: definePanels(panels) });

describe('the widget catalogue', () => {
  it('shows a panel whose capabilities the collector reports', () => {
    const sim = simWith([panel('wear', ['TyreWear'])]);

    expect(panelsFor(sim, ['TyreWear']).map((p) => p.id)).toEqual(['wear']);
  });

  /**
   * The platform's rule for staying simulator-agnostic, enforced at the point it matters: a
   * simulator that cannot report a channel simply has no panel for it, rather than a panel showing
   * dashes or zeroes.
   */
  it('hides a panel the collector cannot feed', () => {
    const sim = simWith([panel('wear', ['TyreWear'])]);

    expect(panelsFor(sim, ['TyrePressure'])).toEqual([]);
  });

  it('requires every declared capability, not merely one of them', () => {
    const sim = simWith([panel('combined', ['TyreWear', 'TyrePressure'])]);

    expect(panelsFor(sim, ['TyreWear'])).toEqual([]);
    expect(panelsFor(sim, ['TyreWear', 'TyrePressure'])).toHaveLength(1);
  });

  it('fills in a minimum for a simulator that never mentioned one', () => {
    const sim = simWith([panel('wear', ['TyreWear'])]);

    expect(panelsFor(sim, ['TyreWear'])[0]?.minSize).toEqual({ w: 2, h: 3 });
  });

  /**
   * The union's whole value: a driver column cannot be handed a widget that has no car to be about.
   */
  it('narrows a mixed catalogue to the widgets a driver column can mount', () => {
    const sim = simWith([panel('wear', ['TyreWear']), roomPanel('tower')]);

    const ids = panelsFor(sim, ['TyreWear'])
      .filter(isDriverWidget)
      .map((p) => p.id);

    expect(ids).toEqual(['wear']);
  });
});
