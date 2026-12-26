import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { ClassList, ClassMark } from '@race-intelligence/shared/race/ClassMark.tsx';
import { CarName } from '@race-intelligence/shared/sessions/CarName.tsx';
import { SimBaseContext } from '@race-intelligence/shared/sim/sim.ts';
import { Picture } from '@race-intelligence/shared/ui/Picture.tsx';
import { classGroups } from './classGroups';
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
    ).toEqual({
      livery: address(12473, 'small'),
      manufacturer: { logo: address(10395, 'thumb'), name: 'Ferrari' },
    });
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
      expect(pictures.recorded(details)).toEqual({
        livery: null,
        manufacturer: { logo: null, name: undefined },
      });
    },
  );
});

it('names a class, and not one that is unknown', () => {
  expect(carClassName('1703')).toBe('GTR 3');
  expect(carClassName('999999')).toBeUndefined();
  expect(carClassName('__proto__')).toBeUndefined();
});

/** The pictures that are asked for from now on. They come when the test says so. */
function stubImages() {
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
  return asked;
}

describe('the mark of a class', () => {
  afterEach(() => vi.unstubAllGlobals());

  function renderMarks(id: string) {
    const asked = stubImages();
    const { container } = render(
      <SimBaseContext value={RACEROOM_BASE}>
        <ClassMark index={0} id={id} />
        <ClassMark index={0} id={id} />
      </SimBaseContext>,
    );

    return {
      asked,
      logos: () => container.querySelectorAll('image'),
      shapes: () => container.querySelectorAll('circle[r="5"]'),
    };
  }

  it('is a shape until the logo is there, which is fetched once', () => {
    const { asked, logos, shapes } = renderMarks('1703');
    expect(asked.map(({ src }) => src)).toEqual([address(1703, 'thumb')]);
    expect(logos()).toHaveLength(0);
    expect(shapes()).toHaveLength(2);
    expect(screen.getAllByRole('img', { name: 'GTR 3' })).toHaveLength(2);

    act(() => asked[0]!.onload());
    expect([...logos()].map((logo) => logo.getAttribute('href'))).toEqual([
      address(1703, 'thumb'),
      address(1703, 'thumb'),
    ]);
    expect(shapes()).toHaveLength(0);

    fireEvent.error(logos()[0]!);
    expect(logos()).toHaveLength(0);
    expect(shapes()).toHaveLength(2);
  });

  it('stays a shape when the logo cannot be loaded', () => {
    const { asked, logos, shapes } = renderMarks('1687');
    act(() => asked[0]!.onerror());
    expect(logos()).toHaveLength(0);
    expect(shapes()).toHaveLength(2);
    expect(screen.getAllByRole('img', { name: 'GTR 1' })).toHaveLength(2);
  });
});

describe('the list of the classes', () => {
  afterEach(() => vi.unstubAllGlobals());

  const list = (classes: ReadonlyMap<string, number>) =>
    render(
      <SimBaseContext value={RACEROOM_BASE}>
        <ClassList classes={classes} />
      </SimBaseContext>,
    ).container;

  it('has the shape, the logo and the name of each', () => {
    const asked = stubImages();
    const container = list(
      new Map([
        ['1717', 0],
        ['12770', 1],
        ['999999', 2],
      ]),
    );
    const items = screen.getAllByRole('listitem');
    expect(items.map((item) => item.textContent)).toEqual([
      'Silhouette Series',
      'DTM 2024',
      'Class 999999',
    ]);
    const marks = () => items.map((item) => item.querySelectorAll('.class-list__mark').length);
    expect(marks()).toEqual([2, 2, 2]);
    expect(container.querySelector('image')).toBeNull();

    // Only one of the logos comes, and the others leave their place empty.
    act(() => asked[0]!.onload());
    act(() => asked[1]!.onerror());
    expect(items.map((item) => item.querySelectorAll('image').length)).toEqual([1, 0, 0]);
    expect(marks()).toEqual([2, 2, 2]);
  });

  it('has classes that count as one together, with a logo for each', () => {
    const asked = stubImages();
    const carClassGroup = classGroups([{ name: 'GT3', ids: ['1704', '13136'] }]);
    render(
      <SimBaseContext value={{ ...RACEROOM_BASE, carClassGroup }}>
        <ClassList
          classes={
            new Map([
              ['1704', 0],
              ['13129', 1],
              ['13136', 0],
            ])
          }
        />
        <ClassMark index={0} id="13136" />
      </SimBaseContext>,
    );
    const items = screen.getAllByRole('listitem');
    expect(items.map((item) => item.textContent)).toEqual(['GT3', 'Hypercars']);

    act(() => asked.forEach((logo) => logo.onload()));
    expect(items.map((item) => item.querySelectorAll('image').length)).toEqual([2, 1]);
    expect(screen.getByRole('img', { name: 'GT3, DTM 2025' })).toBeDefined();
    expect(items[0]!.querySelector('[title="DTM 2025"] image')).not.toBeNull();
    // On the mark of a car, and in the list.
    expect(screen.getAllByRole('img').map((image) => image.getAttribute('aria-label'))).toEqual([
      'GTR 2',
      'DTM 2025',
      'GT3, DTM 2025',
    ]);
  });

  it('is not there without classes', () => {
    expect(list(new Map()).textContent).toBe('');
    expect(screen.queryByRole('list')).toBeNull();
  });
});

describe('a picture on a page', () => {
  it('goes away when it cannot be loaded, and is tried again after another one', () => {
    const { container, rerender } = render(<Picture src="/a" className="a" />);
    const shown = () => container.querySelector('img')?.getAttribute('src');
    expect(shown()).toBe('/a');

    fireEvent.error(container.querySelector('img')!);
    expect(shown()).toBeUndefined();

    rerender(<Picture src="/b" className="a" />);
    expect(shown()).toBe('/b');
    rerender(<Picture src="/a" className="a" />);
    expect(shown()).toBe('/a');
    rerender(<Picture src={null} className="a" />);
    expect(shown()).toBeUndefined();
  });
});

describe("the logo of a car's maker", () => {
  const renderCar = (name: string, manufacturerId: number) =>
    render(
      <SimBaseContext value={RACEROOM_BASE}>
        <CarName name={name} details={{ vehicle: { manufacturerId } }} />
      </SimBaseContext>,
    );

  it('says who that is when the name of the car does not', () => {
    renderCar('Canhard R51', 4596);
    expect(screen.getByRole('img', { name: 'RaceRoom' }).title).toBe('RaceRoom');
  });

  it('says nothing twice', () => {
    renderCar('Ferrari 296 GT3', 10395);
    expect(screen.queryByRole('img')).toBeNull();
    expect(screen.getByRole('presentation').title).toBe('');
  });
});
