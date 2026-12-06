import { Icon, type IconDefinition, monitorIcon, moonIcon, sunIcon } from '@mysync/site-icons';
import { useEffect, useState } from 'react';
import { applyTheme, rememberTheme, storedTheme, type Theme } from './theme';

const themes: { value: Theme; label: string; icon: IconDefinition }[] = [
  { value: 'system', label: 'Match the system', icon: monitorIcon },
  { value: 'light', label: 'Light', icon: sunIcon },
  { value: 'dark', label: 'Dark', icon: moonIcon },
];

export interface ThemeSwitcherProps {
  /** Where the choice is remembered in localStorage: one key per web app (`mysync-site:theme`). */
  storageKey: string;
}

/** System, light or dark, as a radio group of three icon buttons. */
export function ThemeSwitcher({ storageKey }: ThemeSwitcherProps) {
  const [theme, setTheme] = useState<Theme>(() => storedTheme(storageKey));

  useEffect(() => {
    applyTheme(theme);
    rememberTheme(storageKey, theme);
  }, [theme, storageKey]);

  return (
    <div className="theme-switcher" role="radiogroup" aria-label="Colour theme">
      {themes.map(({ value, label, icon }) => (
        <button
          key={value}
          type="button"
          role="radio"
          aria-checked={theme === value}
          aria-label={label}
          title={label}
          className={theme === value ? 'selected' : undefined}
          onClick={() => setTheme(value)}
        >
          <Icon icon={icon} size={16} />
        </button>
      ))}
    </div>
  );
}
