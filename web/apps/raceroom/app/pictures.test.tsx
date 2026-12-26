import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ClassMark } from '@race-intelligence/shared/race/ClassMark.tsx';
import { SimBaseContext } from '@race-intelligence/shared/sim/sim.ts';
import { Picture } from '@race-intelligence/shared/ui/Picture.tsx';
import { RACEROOM_BASE } from './simBase';

const { pictures, carClassName } = RACEROOM_BASE;
const address = (id: number, size: string) =>
  `https://game.raceroom.com/store/image_redirect?id=${id}&size=${size}`;

describe("RaceRoom's pictures", () => {
  it('have the address that its developer gives', () => {
    expect(pictures.carClass('1703')).toBe(address(1703, 'thumb'));
    expect(pictures.livery('12473')).toBe(address(12473, 'small'));
    expect(pictures.layout('9473')).toEqual({
      small: address(9473, 'thumb'),
      large: address(9473, 'small'),
    });
    expect(
      pictures.recorded({ vehicle: { liveryId: 12473, manufacturerId: 10395, modelId: 12405 } }),
    ).toEqual({ livery: address(12473, 'small'), manufacturer: address(10395, 'thumb') });
  });

  it.each(['-1', '0', '', 'a', '1&size=full', '../1'])('are not asked for with %j', (id) => {
    expect([pictures.carClass(id), pictures.livery(id), pictures.layout(id)]).toEqual([
      null,
      null,
      null,
    ]);
  });

  it.each([undefined, null, {}, { vehicle: { liveryId: -1 } }])(
    'are not there for %j',
    (details) => {
      expect(pictures.recorded(details)).toEqual({ livery: null, manufacturer: null });
    },
  );
});

it('names a class, and not one that is unknown', () => {
  expect(carClassName('1703')).toBe('GTR 3');
  expect(carClassName('999999')).toBeUndefined();
});

describe('the mark of a class', () => {
  afterEach(() => vi.unstubAllGlobals());

  function renderMarks(id: string) {
    const asked: { src: string; onload: () => void; onerror: () => void }[] = [];
    vi.stubGlobal(
      'Image',
      class {
        src = '';
        onload = () => {};
        onerror = () => {};
        constructor() {
          asked.push(this);
        }
      },
    );
    const { container } = render(
      <SimBaseContext value={RACEROOM_BASE}>
        <ClassMark index={0} id={id} />
        <ClassMark index={0} id={id} />
      </SimBaseContext>,
    );

    return { asked, logos: () => container.querySelectorAll('image') };
  }

  it('is a shape until the logo is there, which is fetched once', () => {
    const { asked, logos } = renderMarks('1703');
    expect(asked.map(({ src }) => src)).toEqual([address(1703, 'thumb')]);
    expect(logos()).toHaveLength(0);
    expect(screen.getAllByRole('img', { name: 'GTR 3' })).toHaveLength(2);

    act(() => asked[0]!.onload());
    expect([...logos()].map((logo) => logo.getAttribute('href'))).toEqual([
      address(1703, 'thumb'),
      address(1703, 'thumb'),
    ]);
  });

  it('stays a shape when the logo cannot be loaded', () => {
    const { asked, logos } = renderMarks('1687');
    act(() => asked[0]!.onerror());
    expect(logos()).toHaveLength(0);
    expect(screen.getAllByRole('img', { name: 'GTR 1' })).toHaveLength(2);
  });
});

describe('a picture on a page', () => {
  it('goes away when it cannot be loaded, and the next one is tried', () => {
    const { container, rerender } = render(<Picture src="/a" className="a" />);
    const shown = () => container.querySelector('img')?.getAttribute('src');
    expect(shown()).toBe('/a');

    fireEvent.error(container.querySelector('img')!);
    expect(shown()).toBeUndefined();

    rerender(<Picture src="/b" className="a" />);
    expect(shown()).toBe('/b');
    rerender(<Picture src={null} className="a" />);
    expect(shown()).toBeUndefined();
  });

  it('goes away when it failed before the page was ready', () => {
    const complete = vi.spyOn(HTMLImageElement.prototype, 'complete', 'get').mockReturnValue(true);
    const { container } = render(<Picture src="/a" className="a" />);
    complete.mockRestore();
    expect(container.querySelector('img')).toBeNull();
  });
});
