import axe from 'axe-core';
import { expect } from 'vitest';

/**
 * Finds nothing wrong with what is on screen, and every table has a name and names its rows. Nothing has a size or a colour in
 * a test, so those rules are only checked in a real browser.
 */
export async function expectAccessible(): Promise<void> {
  const { violations } = await axe.run(document, {
    resultTypes: ['violations'],
    rules: {
      'color-contrast': { enabled: false },
      'target-size': { enabled: false },
      // Of the document around the app, which a test does not have.
      'html-has-lang': { enabled: false },
    },
  });
  expect(
    violations.flatMap(({ id, nodes }) => nodes.map(({ html }) => `${id}: ${html.slice(0, 200)}`)),
  ).toEqual([]);
  expect(
    [...document.querySelectorAll('table')]
      .filter(({ caption }) => !caption?.textContent)
      .map(({ className }) => className),
  ).toEqual([]);
  expect(
    [...document.querySelectorAll('tbody tr:not(:has(> th[scope="row"]))')].map(({ outerHTML }) =>
      outerHTML.slice(0, 200),
    ),
  ).toEqual([]);
}
