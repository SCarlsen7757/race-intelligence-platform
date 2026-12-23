import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { ThemeButton } from './ThemeButton';
import { THEME_SCRIPT } from './theme';

let systemDark = false;
const root = document.documentElement;

beforeEach(() => {
  systemDark = false;
  vi.stubGlobal('matchMedia', () => ({
    matches: systemDark,
    addEventListener: () => {},
    removeEventListener: () => {},
  }));
});

afterEach(() => {
  vi.unstubAllGlobals();
  localStorage.clear();
  delete root.dataset.theme;
});

const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }));

it('remembers a theme that differs from the system, and forgets it on the way back', () => {
  render(<ThemeButton />);

  press('Dark theme');
  expect(root.dataset.theme).toBe('dark');
  expect(localStorage.getItem('theme')).toBe('dark');

  press('Light theme');
  expect(root.dataset.theme).toBe('');
  expect(localStorage.getItem('theme')).toBeNull();
});

it('starts from the system theme', () => {
  systemDark = true;
  render(<ThemeButton />);

  expect(screen.getByRole('button', { name: 'Light theme' })).toBeDefined();
});

it('follows a choice made in another tab', () => {
  render(<ThemeButton />);

  localStorage.setItem('theme', 'dark');
  act(() => {
    window.dispatchEvent(new StorageEvent('storage', { key: 'theme' }));
  });

  expect(screen.getByRole('button', { name: 'Light theme' })).toBeDefined();
});

it('is applied by the script in the head before the page is drawn', () => {
  localStorage.setItem('theme', 'dark');

  // The very text that is put in the document.
  // eslint-disable-next-line @typescript-eslint/no-implied-eval, @typescript-eslint/no-unsafe-call
  new Function(THEME_SCRIPT)();

  expect(root.dataset.theme).toBe('dark');
});
