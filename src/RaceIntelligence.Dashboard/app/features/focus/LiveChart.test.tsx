import { act, render } from '@testing-library/react';
import { beforeAll, beforeEach, describe, expect, it, vi } from 'vitest';
import type { CarFrameMessage, FocusFrame } from '../../shared/live/contracts';
import { LiveStore, TRACE_CAPACITY } from '../../shared/live/store';
import { LiveChart, type LiveChartSpec } from './LiveChart';
import { carFrame } from '../../testing/carFrame';

/**
 * uPlot is replaced rather than driven, because what this component promises is about *when* it
 * talks to the chart, not about pixels: how many charts it builds, what it hands them, and when it
 * stops. None of that is observable through a real canvas, and the jsdom stub cannot rasterise one
 * anyway. The real integration is covered by the panels that mount a live chart for effect.
 */
const uplot = vi.hoisted(() => ({
  builds: [] as {
    options: {
      series: { label: string; show?: boolean }[];
      plugins?: { hooks: { drawClear?: (chart: unknown) => void } }[];
    };
    data: unknown[];
    setData: ReturnType<typeof vi.fn>;
    setSize: ReturnType<typeof vi.fn>;
    setSeries: ReturnType<typeof vi.fn>;
    destroy: ReturnType<typeof vi.fn>;
  }[],
}));

vi.mock('uplot', () => {
  class FakeUPlot {
    readonly setData = vi.fn();
    readonly setSize = vi.fn();
    readonly setSeries = vi.fn();
    readonly destroy = vi.fn();

    constructor(options: unknown, data: unknown[]) {
      uplot.builds.push({
        options: options as { series: { label: string; show?: boolean }[] },
        data,
        setData: this.setData,
        setSize: this.setSize,
        setSeries: this.setSeries,
        destroy: this.destroy,
      });
    }
  }

  return { default: FakeUPlot };
});

/**
 * A container with a size, and an observer that can be made to fire.
 *
 * jsdom lays nothing out — every element measures zero by zero — and its `ResizeObserver` stub in
 * `vitest.setup.ts` never fires, both of which are fine for every other test here and neither of
 * which is fine for the one thing this pair exists to check: that a chart follows the tile it is
 * in. So the size is stated and the observer is driven by hand.
 */
const box = { width: 400, height: 200 };
let fireResize: () => void = () => {};

beforeAll(() => {
  for (const property of ['clientWidth', 'clientHeight'] as const) {
    Object.defineProperty(HTMLDivElement.prototype, property, {
      configurable: true,
      get: () => (property === 'clientWidth' ? box.width : box.height),
    });
  }

  globalThis.ResizeObserver = class {
    constructor(private readonly callback: () => void) {}
    observe() {
      fireResize = () => {
        this.callback();
      };
    }
    unobserve() {}
    disconnect() {
      fireResize = () => {};
    }
  } as unknown as typeof ResizeObserver;
});

const DRIVER = 'id:2';

function focusFrame(overrides: Partial<FocusFrame> = {}): CarFrameMessage {
  return carFrame('Fast', {
    driverKey: DRIVER,
    capturedAtUtc: '2026-08-16T12:00:00Z',
    simulationTime: 0,
    lapNumber: 1,
    sector: 1,
    speedMetersPerSecond: 50,
    throttle: 1,
    brake: 0,
    steering: 0,
    engineRpm: 6000,
    fuelLeftLiters: 40,
    brakePressureKiloNewtons: [],
    ...overrides,
  });
}

/**
 * A chart whose spec is rebuilt on every render, which is exactly the shape the old components
 * forbade by convention. `unused` exists only to force a re-render without changing anything the
 * chart is pointed at.
 */
function Harness({
  store,
  driverKey,
  hidden,
}: {
  store: LiveStore;
  driverKey: string;
  /** Changed by a test purely to force a re-render. Nothing reads it. */
  unused?: number;
  hidden?: readonly string[];
}) {
  const spec: LiveChartSpec = {
    capacity: TRACE_CAPACITY,
    scales: { pedal: { range: [0, 1] } },
    series: [
      {
        id: 'throttle',
        label: 'Throttle',
        scale: 'pedal',
        stroke: '#0f0',
        buffer: () => store.tracesFor(driverKey).throttle,
      },
      {
        id: 'brake',
        label: 'Brake',
        scale: 'pedal',
        stroke: '#f00',
        buffer: () => store.tracesFor(driverKey).brake,
      },
    ],
  };

  return (
    <LiveChart
      store={store}
      driverKey={driverKey}
      spec={spec}
      {...(hidden === undefined ? {} : { hidden })}
    />
  );
}

function following(): LiveStore {
  const store = new LiveStore();
  store.setFollowedDrivers([DRIVER]);

  return store;
}

/** Lets the rAF-backed paint loop run. The setup file schedules animation frames as timers. */
async function paint() {
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 40));
  });
}

beforeEach(() => {
  uplot.builds.length = 0;
  box.width = 400;
  box.height = 200;
});

describe('LiveChart', () => {
  /**
   * A tile is dragged, and the trace has to follow it — in both directions.
   *
   * Every chart used to take a fixed pixel height chosen at its call site, and the observer passed
   * that frozen number straight back to `setSize`, so the only axis that ever responded was width.
   * Dragging the inputs tile taller added a band of empty space under the legend and nothing else.
   */
  describe('the size of the tile it is in', () => {
    it('opens at the size of its container', () => {
      box.width = 640;
      box.height = 300;

      render(<Harness store={following()} driverKey={DRIVER} />);

      expect(uplot.builds[0]!.options).toMatchObject({ width: 640, height: 300 });
    });

    it('follows the container taller, without rebuilding the chart', async () => {
      render(<Harness store={following()} driverKey={DRIVER} />);

      box.height = 320;
      await act(async () => {
        fireResize();
        await new Promise((resolve) => setTimeout(resolve, 40));
      });

      expect(uplot.builds[0]!.setSize).toHaveBeenCalledWith({ width: 400, height: 320 });
      // The whole reason this is a resize and not a rebuild: a rebuilt chart starts empty, which on
      // a tyre trace is fifteen minutes of stint disappearing because somebody dragged a corner.
      expect(uplot.builds).toHaveLength(1);
      expect(uplot.builds[0]!.destroy).not.toHaveBeenCalled();
    });

    /**
     * The guard that makes a `ResizeObserver` loop impossible rather than unlikely. Resizing the
     * canvas inside the observed box is the documented way to produce "loop completed with
     * undelivered notifications", and a loop needs a change on every pass to sustain itself.
     */
    it('does nothing when the container has not actually changed', async () => {
      render(<Harness store={following()} driverKey={DRIVER} />);

      await act(async () => {
        fireResize();
        fireResize();
        await new Promise((resolve) => setTimeout(resolve, 40));
      });

      expect(uplot.builds[0]!.setSize).not.toHaveBeenCalled();
    });

    /** A container that has not been laid out yet measures zero, and a chart built at zero draws
        nothing and does not always recover. */
    it('never draws shorter than its floor', () => {
      box.height = 0;

      render(<Harness store={following()} driverKey={DRIVER} />);

      expect(uplot.builds[0]!.options).toMatchObject({ height: 96 });
    });
  });

  /**
   * The point of the whole component. Three separate chart components used to key their effect on
   * the caller's own functions, which meant an inline arrow destroyed and rebuilt the chart on
   * every render of the parent — survivable only because a comment told every caller to hoist them
   * to module scope, a rule enforced by nothing. Holding the spec in a ref removes the rule.
   */
  it('does not rebuild the chart when the caller passes a fresh spec object', async () => {
    const store = following();
    const { rerender } = render(<Harness store={store} driverKey={DRIVER} unused={1} />);

    expect(uplot.builds).toHaveLength(1);

    rerender(<Harness store={store} driverKey={DRIVER} unused={2} />);
    rerender(<Harness store={store} driverKey={DRIVER} unused={3} />);

    expect(uplot.builds).toHaveLength(1);
    expect(uplot.builds[0]!.destroy).not.toHaveBeenCalled();
  });

  /**
   * The other half of the same rule: the stream *is* keyed on, because another driver's rings are
   * different objects and repainting the old chart would draw one car's stint under another car's
   * name.
   */
  it('rebuilds against fresh rings when the driver changes', () => {
    const store = following();
    store.setFollowedDrivers([DRIVER, 'id:9']);
    const { rerender } = render(<Harness store={store} driverKey={DRIVER} />);

    rerender(<Harness store={store} driverKey="id:9" />);

    expect(uplot.builds).toHaveLength(2);
    expect(uplot.builds[0]!.destroy).toHaveBeenCalled();
  });

  /**
   * A channel the simulator did not report has to reach uPlot as null, because that is the only
   * value it treats as a break in the line. NaN is drawn as a number and silently bridged, which
   * is a confident line through data nobody captured.
   */
  it('hands unreported samples over as gaps rather than as numbers', async () => {
    const store = following();
    store.apply(focusFrame({ throttle: 1 }));
    store.apply(focusFrame({ throttle: null }));
    store.apply(focusFrame({ throttle: 0.5 }));

    render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    const [, throttle] = uplot.builds[0]!.setData.mock.lastCall![0] as (number | null)[][];
    expect(throttle).toEqual([1, null, 0.5]);
  });

  /**
   * A partially filled ring is right-aligned against the fixed x range, so a stream five seconds
   * old occupies the last sixth of a thirty-second window instead of being stretched across it.
   */
  it('right-aligns a partly filled ring against the full window', async () => {
    const store = following();
    store.apply(focusFrame());
    store.apply(focusFrame());

    render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    const [xs] = uplot.builds[0]!.setData.mock.lastCall![0] as [Float64Array];
    expect(Array.from(xs)).toEqual([TRACE_CAPACITY - 2, TRACE_CAPACITY - 1]);
  });

  /**
   * Rings can advance far more slowly than the screen refreshes, so a loop that repainted every
   * frame would copy them into uPlot dozens of times over for data that had not changed.
   */
  it('repaints only when the rings have actually advanced', async () => {
    const store = following();
    store.apply(focusFrame());

    render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    const settled = uplot.builds[0]!.setData.mock.calls.length;
    await paint();
    expect(uplot.builds[0]!.setData.mock.calls.length).toBe(settled);

    store.apply(focusFrame());
    await paint();
    expect(uplot.builds[0]!.setData.mock.calls.length).toBe(settled + 1);
  });

  /**
   * The whole reason visibility is a prop rather than part of the spec. A rebuild would throw away
   * the drawn window — on a tyre chart, fifteen minutes of stint vanishing and slowly coming back
   * because somebody wanted to look at one corner.
   */
  it('turns a channel off in place rather than rebuilding the chart', async () => {
    const store = following();
    const { rerender } = render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    rerender(<Harness store={store} driverKey={DRIVER} hidden={['brake']} />);

    expect(uplot.builds).toHaveLength(1);
    expect(uplot.builds[0]!.destroy).not.toHaveBeenCalled();
    // One-based to the caller: index 0 is the x axis, so brake is the second series.
    expect(uplot.builds[0]!.setSeries).toHaveBeenCalledWith(2, { show: false });
  });

  /**
   * A hidden channel still needs a column as long as the x axis, but it need not be *its* column —
   * and building that is the copying this exists to avoid. What matters to a reader is that the
   * line is empty and the visible one is untouched.
   */
  it('stops drawing a hidden channel without disturbing the others', async () => {
    const store = following();
    store.apply(focusFrame({ throttle: 1, brake: 0.5 }));

    const { rerender } = render(<Harness store={store} driverKey={DRIVER} hidden={['brake']} />);
    await paint();

    const [, throttle, brake] = uplot.builds[0]!.setData.mock.lastCall![0] as (number | null)[][];
    expect(throttle).toEqual([1]);
    expect(brake).toEqual([null]);

    // And it comes back with its own readings rather than staying blank.
    rerender(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    const [, , restored] = uplot.builds[0]!.setData.mock.lastCall![0] as (number | null)[][];
    expect(restored).toEqual([0.5]);
  });

  /**
   * A toggle changes what should be on screen without advancing any ring, so the version guard
   * would otherwise hold the old picture until the next sample happened to arrive — up to a second
   * on a tyre channel, which reads as a control that did not work.
   */
  it('repaints immediately when a channel is toggled', async () => {
    const store = following();
    store.apply(focusFrame());

    const { rerender } = render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    const settled = uplot.builds[0]!.setData.mock.calls.length;
    rerender(<Harness store={store} driverKey={DRIVER} hidden={['brake']} />);
    await paint();

    expect(uplot.builds[0]!.setData.mock.calls.length).toBe(settled + 1);
  });

  /**
   * A chart rebuilt for another car has to come back narrowed the same way. Without this, changing
   * driver would quietly undo the channels the user had turned off.
   */
  it('keeps hidden channels hidden when the chart is rebuilt for another driver', () => {
    const store = following();
    store.setFollowedDrivers([DRIVER, 'id:9']);
    const { rerender } = render(<Harness store={store} driverKey={DRIVER} hidden={['brake']} />);

    rerender(<Harness store={store} driverKey="id:9" hidden={['brake']} />);

    const rebuilt = uplot.builds[1]!.options.series;
    expect(rebuilt.find((entry) => entry.label === 'Brake')?.show).toBe(false);
    expect(rebuilt.find((entry) => entry.label === 'Throttle')?.show).toBe(true);
  });

  /** A chart left painting after its panel closed would keep a dead driver's loop alive forever. */
  it('stops painting and destroys the chart on unmount', async () => {
    const store = following();
    const { unmount } = render(<Harness store={store} driverKey={DRIVER} />);
    await paint();

    unmount();
    const settled = uplot.builds[0]!.setData.mock.calls.length;
    await paint();

    expect(uplot.builds[0]!.destroy).toHaveBeenCalled();
    expect(uplot.builds[0]!.setData.mock.calls.length).toBe(settled);
  });
});

/**
 * A stand-in for the parts of uPlot the band hook touches.
 *
 * A linear scale is enough: the hook's job is to turn three numbers into a rectangle and a line in
 * the right order, and whether uPlot maps 90 °C to pixel 40 or pixel 41 is uPlot's business.
 */
function fakeChart() {
  const ctx = {
    save: vi.fn(),
    restore: vi.fn(),
    beginPath: vi.fn(),
    rect: vi.fn(),
    clip: vi.fn(),
    fillRect: vi.fn(),
    moveTo: vi.fn(),
    lineTo: vi.fn(),
    stroke: vi.fn(),
    fillStyle: '',
    strokeStyle: '',
    lineWidth: 0,
  };

  return {
    ctx,
    bbox: { left: 0, top: 0, width: 200, height: 100 },
    // 0 °C at the bottom, 200 °C at the top of a 100px plot.
    valToPos: (value: number) => 100 - value / 2,
  };
}

function bandHook(spec: LiveChartSpec) {
  const store = following();
  // Rendered directly rather than through `Harness`, which owns its own spec by design — the point
  // of that component is that a caller cannot pass one in.
  render(<LiveChart store={store} driverKey={DRIVER} spec={spec} />);

  return uplot.builds.at(-1)!.options.plugins?.[0]?.hooks.drawClear;
}

describe('LiveChart operating window', () => {
  const seriesOnly: LiveChartSpec = {
    capacity: TRACE_CAPACITY,
    series: [
      { id: 'fl', label: 'FL', stroke: '#fff', buffer: () => following().tracesFor(DRIVER).speed },
    ],
  };

  /** A chart with no window to draw should not carry a plugin that draws nothing. */
  it('registers no plugin at all when the spec declares no band', () => {
    expect(bandHook(seriesOnly)).toBeUndefined();
  });

  it('fills between cold and hot, and marks the optimum', () => {
    const hook = bandHook({
      ...seriesOnly,
      band: { read: () => ({ cold: 70, hot: 110, optimal: 90 }) },
    })!;

    const chart = fakeChart();
    hook(chart);

    // 110 °C is the top of the band and so the smaller y: 100 - 55 = 45, down to 100 - 35 = 65.
    expect(chart.ctx.fillRect).toHaveBeenCalledWith(0, 45, 200, 20);
    expect(chart.ctx.stroke).toHaveBeenCalled();
    // Clipped, or a window the data does not reach paints over the axis and the panel.
    expect(chart.ctx.clip).toHaveBeenCalled();
    expect(chart.ctx.restore).toHaveBeenCalled();
  });

  /**
   * The whole point of a band read from the simulator: one that does not report a window gets no
   * band, never a plausible-looking one invented from a nominal value.
   */
  it('draws nothing when the simulator reports no window', () => {
    const hook = bandHook({ ...seriesOnly, band: { read: () => null } })!;

    const chart = fakeChart();
    hook(chart);

    expect(chart.ctx.fillRect).not.toHaveBeenCalled();
    expect(chart.ctx.stroke).not.toHaveBeenCalled();
  });

  /** Bounds and optimum are independent, so a partial window still draws the half it has. */
  it('marks an optimum reported without bounds', () => {
    const hook = bandHook({ ...seriesOnly, band: { read: () => ({ optimal: 90 }) } })!;

    const chart = fakeChart();
    hook(chart);

    expect(chart.ctx.fillRect).not.toHaveBeenCalled();
    expect(chart.ctx.stroke).toHaveBeenCalled();
  });
});
