import { FAVICON_DATA_URL } from '@mysync/site-icons';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { vi } from 'vitest';
import { CopyButton, ErrorPage, Favicon, Page, PageContent, PageFooter, PageHeader, storedTheme, ThemeSwitcher, Wordmark } from './index';

const KEY = 'test-app:theme';
const theme = () => document.documentElement.getAttribute('data-theme');

describe('ThemeSwitcher', () => {
  it('follows the system until a choice, then applies and remembers it under its own key', async () => {
    render(<ThemeSwitcher storageKey={KEY} />);
    expect(theme()).toBeNull();
    expect(screen.getByRole('radio', { name: 'Match the system' }).getAttribute('aria-checked')).toBe('true');

    await userEvent.click(screen.getByRole('radio', { name: 'Dark' }));
    expect(theme()).toBe('dark');
    expect(window.localStorage.getItem(KEY)).toBe('dark');
    expect(storedTheme(KEY)).toBe('dark');

    await userEvent.click(screen.getByRole('radio', { name: 'Match the system' }));
    expect(theme()).toBeNull();
    expect(window.localStorage.getItem(KEY)).toBeNull();
  });

  it('draws its choices with the set’s icons', () => {
    const { container } = render(<ThemeSwitcher storageKey={KEY} />);
    expect([...container.querySelectorAll('svg')].map((svg) => svg.getAttribute('data-icon'))).toEqual(['monitor', 'sun', 'moon']);
  });

  it('ignores a stored value it does not know', () => {
    window.localStorage.setItem(KEY, 'neon');
    expect(storedTheme(KEY)).toBe('system');
  });
});

describe('CopyButton', () => {
  it('copies, then shows a tick for a moment', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', { value: { writeText }, configurable: true });
    try {
      const { container } = render(<CopyButton text="abc" label="Copy the hash" />);
      expect(container.querySelector('svg')?.getAttribute('data-icon')).toBe('copy');

      await userEvent.click(screen.getByRole('button', { name: 'Copy the hash' }));
      expect(writeText).toHaveBeenCalledWith('abc');
      expect(screen.getByRole('button', { name: 'Copied' })).toBeTruthy();
      expect(container.querySelector('svg')?.getAttribute('data-icon')).toBe('check');

      await act(() => vi.advanceTimersByTimeAsync(1600));
      expect(screen.getByRole('button', { name: 'Copy the hash' })).toBeTruthy();
    } finally {
      vi.useRealTimers();
    }
  });

  it('draws a 16 px icon in a small button', () => {
    const { container } = render(<CopyButton text="abc" label="Copy" className="small" />);
    expect(container.querySelector('svg')?.getAttribute('width')).toBe('16');
  });
});

describe('the layout', () => {
  it('lays a page out as header, content and footer', () => {
    const { container } = render(
      <Page>
        <PageHeader title="Q3 reports" meta="142 files" actions={<ThemeSwitcher storageKey={KEY} />} />
        <PageContent>body</PageContent>
        <PageFooter>
          <Wordmark>0.19.1</Wordmark>
        </PageFooter>
      </Page>,
    );
    expect(screen.getByRole('heading', { level: 1, name: 'Q3 reports' })).toBeTruthy();
    expect(container.querySelector('.site-header .header-meta')?.textContent).toBe('142 files');
    expect(screen.getByRole('main').textContent).toBe('body');
    expect(screen.getByRole('contentinfo').textContent).toBe('mysync0.19.1');
    expect(container.querySelector('.site-footer .logo-mark')).toBeTruthy();
  });

  it('shows an error page with the warning sign and a theme switcher', () => {
    render(
      <ErrorPage title="Broken" themeStorageKey={KEY}>
        <p>Try again.</p>
      </ErrorPage>,
    );
    expect(screen.getByRole('alert').querySelector('svg[data-icon="alert"]')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Broken' })).toBeTruthy();
    expect(screen.getByRole('radiogroup', { name: 'Colour theme' })).toBeTruthy();
  });
});

describe('Favicon', () => {
  it('puts the mark into <head> as a data URL', () => {
    render(<Favicon />);
    const link = document.head.querySelector('link[rel="icon"]');
    expect(link?.getAttribute('href')).toBe(FAVICON_DATA_URL);
    expect(link?.getAttribute('type')).toBe('image/svg+xml');
  });
});
