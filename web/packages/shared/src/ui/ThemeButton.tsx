import { setTheme, useTheme } from './theme';

/** Says which theme it switches to. */
export function ThemeButton() {
  const other = useTheme() === 'dark' ? 'light' : 'dark';

  return (
    <button type="button" className="button" onClick={() => setTheme(other)}>
      {other === 'light' ? 'Light theme' : 'Dark theme'}
    </button>
  );
}
