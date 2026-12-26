import { act, cleanup, render } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { useCanvas } from './useCanvas';

describe('useCanvas', () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
    vi.restoreAllMocks();
    vi.resetModules();
  });

  it('draws a chart that is out of sight once, when it comes back', () => {
    let tell!: (entries: { target: Element; isIntersecting: boolean }[]) => void;
    vi.stubGlobal(
      'IntersectionObserver',
      class {
        constructor(told: typeof tell) {
          tell = told;
        }
        observe() {}
        unobserve() {}
      },
    );
    vi.spyOn(HTMLCanvasElement.prototype, 'clientWidth', 'get').mockReturnValue(100);
    const drawn: string[] = [];
    const Chart = ({ what }: { what: () => void }) => <canvas ref={useCanvas(what)} />;
    const show = (name: string) => <Chart what={() => drawn.push(name)} />;

    const { container, rerender } = render(show('first'));
    const target = container.querySelector('canvas')!;
    const see = (isIntersecting: boolean) => act(() => tell([{ target, isIntersecting }]));
    drawn.length = 0;

    see(false);
    rerender(show('second'));
    rerender(show('third'));
    expect(drawn).toEqual([]);

    see(true);
    expect(drawn).toEqual(['third']);
    rerender(show('fourth'));
    expect(drawn).toEqual(['third', 'fourth']);
  });
});
