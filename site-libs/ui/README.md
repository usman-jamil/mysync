# @mysync/site-ui

The look every mysync web page shares: design tokens, the light and dark themes, the page layout,
and small components. Built on `@mysync/site-icons`. Nx project `site-ui`, tags `stack:mysync`,
`type:web-lib`.

Importing the package brings its stylesheet (`src/styles.css`); an app's own CSS comes after it
and holds only what is particular to that app.

## Contents

| Export | What |
|---|---|
| `Page`, `PageHeader`, `PageContent`, `PageFooter` | The page: a header band (title, actions, a meta line), the main column, a quiet footer |
| `Panel` | A bordered card (`section.panel`) |
| `ErrorPage` | A page that couldn't show what it should: warning icon, title, text, the theme switcher |
| `Wordmark`, `Favicon` | The mark with "mysync" (and an optional version); the favicon `<link>`, hoisted by React 19 |
| `ThemeSwitcher`, `storedTheme`, `applyTheme`, `rememberTheme` | System / light / dark, remembered under a key each app chooses |
| `CopyButton`, `useCopy` | Copy to the clipboard, with a tick for a moment |

## Tokens (`styles.css`)

`--bg`, `--surface`, `--surface-2`, `--text`, `--muted`, `--border`, `--accent`, `--danger`,
`--folder`, `--mono`, … in light and dark (`prefers-color-scheme`, or `data-theme` on `<html>`),
plus `--icon-accent`, `--icon-ink` and `--icon-conflict` for the icons.

## Usage

```tsx
import { applyTheme, Page, PageContent, PageHeader, storedTheme, ThemeSwitcher } from '@mysync/site-ui';

const THEME_KEY = 'my-app:theme';
applyTheme(storedTheme(THEME_KEY)); // before the first render: no flash of the other theme

<Page>
  <PageHeader title="Title" actions={<ThemeSwitcher storageKey={THEME_KEY} />} />
  <PageContent>…</PageContent>
</Page>
```

Everything works under the publication page's CSP: no inline `<style>` or `<script>`, no images
or fonts, no `dangerouslySetInnerHTML`.
