import { describe, expect, it } from 'vitest';
import {
  minSizeFor,
  panelsFor,
  WIDGET_GRID_COLUMNS,
  WIDGET_SIZES,
} from '@race-intelligence/shared/wall/catalogue.ts';
import { RACEROOM } from './sim';

describe('the RaceRoom widgets', () => {
  /**
   * The RaceRoom panels are registered as a side effect of importing the module, so this is what
   * catches a capability name that no longer matches the C# enum — a typo there would silently
   * hide the panel forever.
   */
  it('registers the RaceRoom panels against real capability names', () => {
    const ids = panelsFor(RACEROOM, [
      'TyreWear',
      'TyrePressure',
      'TyreTemperature',
      'BrakeTemperature',
      'Damage',
    ]).map((p) => p.id);

    expect(ids).toEqual([
      'car-metrics',
      'pedals',
      'assists',
      'inputs-trace',
      'lap-delta',
      'lap-trend',
      'fuel',
      'systems',
      'events',
      'race-timeline',
      'tyre-pressure',
      'tyre-wear',
      'tyre-temperature',
      'tyre-tread',
      'tyre-grip',
      'brake-temperature',
      'brake-pressure',
      'damage',
    ]);
  });

  /**
   * Damage is the sharpest case for capability gating: the collector advertised it long before
   * anything delivered it, so a panel chosen by game key would have shown four dashes for months.
   */
  it('hides the damage panel for a collector that cannot produce damage', () => {
    const ids = panelsFor(RACEROOM, ['TyreWear']).map((p) => p.id);

    expect(ids).toEqual([
      'car-metrics',
      'pedals',
      'assists',
      'inputs-trace',
      'lap-delta',
      'lap-trend',
      'fuel',
      'systems',
      'events',
      'race-timeline',
      'tyre-wear',
      'tyre-grip',
      'brake-pressure',
    ]);
  });

  /**
   * Several widgets need no capability at all, and that is deliberate rather than an oversight:
   * what the car is doing, what the driver is doing, what the car is set to, and the trace of the
   * last thirty seconds are built from channels every simulator reports. Gating them on a flag
   * would mean remembering to set that flag for every new simulator, to describe data none of them
   * can fail to send. The first four are also exactly the default wall — see `raceroom`.
   *
   * Tyre grip is here for a different reason and it is worth keeping the distinction visible: it
   * has no `SimCapabilities` flag because it rides in the extras document rather than the typed
   * wire, and RaceRoom's mapper writes it unconditionally. The registry being keyed by game key is
   * what gates it — borrowing `TyreWear` would be asserting a relationship between two channels
   * that do not have one.
   */
  it('offers the core widgets to a collector that reports nothing at all', () => {
    expect(panelsFor(RACEROOM, []).map((p) => p.id)).toEqual([
      'car-metrics',
      'pedals',
      'assists',
      'inputs-trace',
      'lap-delta',
      'lap-trend',
      'fuel',
      'systems',
      'events',
      'race-timeline',
      'tyre-grip',
      'brake-pressure',
    ]);
  });

  it('carries a scope, a default size and a minimum size on every RaceRoom widget', () => {
    const widgets = panelsFor(RACEROOM, [
      'TyreWear',
      'TyrePressure',
      'TyreTemperature',
      'BrakeTemperature',
      'BrakeWear',
      'Damage',
      'IncidentPoints',
    ]);

    expect(widgets).not.toHaveLength(0);

    for (const widget of widgets) {
      expect(widget.scope).toBe('driver');
      expect(widget.defaultSize.w).toBeGreaterThan(0);
      expect(widget.defaultSize.h).toBeGreaterThan(0);
      expect(widget.minSize.w).toBeGreaterThan(0);
      expect(widget.minSize.h).toBeGreaterThan(0);
    }
  });

  /**
   * The vocabulary, enforced.
   *
   * Nineteen entries used to nominate their own numbers and between them used five widths and six
   * heights, which is why the wall never packed. A rule nothing checks is how the twentieth widget
   * invents a twentieth size, so this is the check — and it is deliberately about *every registered
   * widget* rather than a list kept in step by hand.
   */
  it('opens every RaceRoom widget at one of the sizes the catalogue has', () => {
    const widgets = panelsFor(RACEROOM, [
      'TyreWear',
      'TyrePressure',
      'TyreTemperature',
      'BrakeTemperature',
      'BrakeWear',
      'Damage',
      'IncidentPoints',
    ]);

    expect(widgets).not.toHaveLength(0);

    for (const widget of widgets) {
      expect(WIDGET_SIZES).toContainEqual(widget.defaultSize);
    }
  });

  /**
   * The minimum is the rule's, not the widget's. A catalogue entry cannot state one at all — the
   * type has no field for it — and this is what proves registration fills it in rather than
   * leaving it to whatever the declaration happened to carry.
   */
  it('derives every minimum from the size the widget opens at', () => {
    const widgets = panelsFor(RACEROOM, ['TyreWear', 'Damage']);

    expect(widgets).not.toHaveLength(0);

    for (const widget of widgets) {
      expect(widget.minSize).toEqual(minSizeFor(widget.defaultSize));
    }
  });

  /**
   * A widget that opened smaller than it may be dragged, or wider than the wall, would be a
   * layout that cannot be satisfied — so the two sizes have to agree with each other and with the
   * grid before the grid ever sees them.
   */
  it('never asks to open smaller than its own minimum, or wider than the grid', () => {
    const widgets = panelsFor(RACEROOM, [
      'TyreWear',
      'TyrePressure',
      'TyreTemperature',
      'BrakeTemperature',
      'BrakeWear',
      'Damage',
      'IncidentPoints',
    ]);

    for (const widget of widgets) {
      expect(widget.defaultSize.w).toBeGreaterThanOrEqual(widget.minSize.w);
      expect(widget.defaultSize.h).toBeGreaterThanOrEqual(widget.minSize.h);
      expect(widget.defaultSize.w).toBeLessThanOrEqual(WIDGET_GRID_COLUMNS);
    }
  });
});
