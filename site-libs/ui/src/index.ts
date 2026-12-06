// @mysync/site-ui: the look every mysync web page shares (site-libs/ui/README.md). Importing it
// brings its styles; an app's own CSS comes after them.

import './styles.css';

export { Favicon, Wordmark } from './brand/brand';
export type { WordmarkProps } from './brand/brand';
export { CopyButton } from './components/copy-button';
export type { CopyButtonProps } from './components/copy-button';
export { useCopy } from './components/use-copy';
export { ErrorPage, Page, PageContent, PageFooter, PageHeader, Panel } from './layout/page';
export type { ErrorPageProps, PageHeaderProps } from './layout/page';
export { applyTheme, rememberTheme, storedTheme } from './theme/theme';
export type { Theme } from './theme/theme';
export { ThemeSwitcher } from './theme/theme-switcher';
export type { ThemeSwitcherProps } from './theme/theme-switcher';
