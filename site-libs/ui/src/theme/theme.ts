// Light, dark, or the system's: `data-theme` on <html> picks the palette in styles.css; without
// it, prefers-color-scheme decides.

export type Theme = 'system' | 'light' | 'dark';

/** The remembered choice; storage can be missing or blocked (private windows), so it's never required. */
export function storedTheme(storageKey: string): Theme {
  try {
    const value = window.localStorage.getItem(storageKey);
    return value === 'light' || value === 'dark' ? value : 'system';
  } catch {
    return 'system';
  }
}

/** Applies a theme to the page. Call it with the stored one before the first render, so it never flashes. */
export function applyTheme(theme: Theme): void {
  const root = document.documentElement;
  if (theme === 'system') root.removeAttribute('data-theme');
  else root.setAttribute('data-theme', theme);
}

/** Remembers a choice (forgets it for `system`); a blocked storage only means it isn't remembered. */
export function rememberTheme(storageKey: string, theme: Theme): void {
  try {
    if (theme === 'system') window.localStorage.removeItem(storageKey);
    else window.localStorage.setItem(storageKey, theme);
  } catch {
    // Not remembered; the choice still applies to this page.
  }
}
