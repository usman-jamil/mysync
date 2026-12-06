import { alertIcon, Icon } from '@mysync/site-icons';
import type { ReactNode } from 'react';
import { ThemeSwitcher } from '../theme/theme-switcher';

/** The whole page: header, content and footer in one column, at least as tall as the window. */
export function Page({ children }: { children: ReactNode }) {
  return <div className="page">{children}</div>;
}

export interface PageHeaderProps {
  title: ReactNode;
  /** A line under the title (dates, counts), its items separated by the caller. */
  meta?: ReactNode;
  /** At the right of the title: usually the theme switcher. */
  actions?: ReactNode;
}

/** The band across the top: the title, its actions and a line of details. */
export function PageHeader({ title, meta, actions }: PageHeaderProps) {
  return (
    <header className="site-header">
      <div className="header-inner">
        <div className="header-top">
          <h1>{title}</h1>
          {actions}
        </div>
        {meta === undefined ? null : <p className="header-meta">{meta}</p>}
      </div>
    </header>
  );
}

/** The main column, its sections spaced evenly. */
export function PageContent({ children }: { children: ReactNode }) {
  return <main className="content">{children}</main>;
}

/** A quiet line at the bottom. */
export function PageFooter({ children }: { children: ReactNode }) {
  return <footer className="site-footer">{children}</footer>;
}

/** A bordered white card, like "Download everything". */
export function Panel({ children, className, labelledBy }: { children: ReactNode; className?: string; labelledBy?: string }) {
  return (
    <section className={className ? `panel ${className}` : 'panel'} aria-labelledby={labelledBy}>
      {children}
    </section>
  );
}

export interface ErrorPageProps {
  title: string;
  children?: ReactNode;
  /** The theme switcher's storage key: an error page can still be switched to dark. */
  themeStorageKey: string;
}

/** A page that couldn't show what it should: the warning sign, what went wrong, what to do. */
export function ErrorPage({ title, children, themeStorageKey }: ErrorPageProps) {
  return (
    <main className="error-state" role="alert">
      <ThemeSwitcher storageKey={themeStorageKey} />
      <Icon icon={alertIcon} size={40} className="error-icon" />
      <h1>{title}</h1>
      {children}
    </main>
  );
}
