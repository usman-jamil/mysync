# @mysync/site-ui

The look every mysync web page shares: design tokens, the light and dark themes, the page layout,
the file list, and small components and controls (the publication page and the page of `mysync web`). Built on `@mysync/site-icons`. Nx project `site-ui`, tags `stack:mysync`,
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
| `FileTable`, `EmptyState` | The virtualized file list (window scrolling, fixed row height, 100,000 rows): the header row and each row's cells come from the app, the frame from here |
| `Breadcrumbs`, `SearchBox` | The folder path as links (each app gives the `href`), the search field with its icon |
| `formatBytes`, `formatCount`, `formatDateTime` | Sizes (binary units), counts, UTC times as the pages write them |

### Controls (`@mysync/site-ui/controls`)

A separate entry point with its own stylesheet (`src/controls/controls.css`), so a page that
doesn't use them (the publication page) doesn't carry their CSS. Import it once, after the base
package: `import '@mysync/site-ui/controls'`.

| Export | What |
|---|---|
| `Button` | `primary`, `secondary` (default), `quiet`, `destructive`; `disabled`, `busy` (a spinner, `aria-busy`, not clickable), `small`, an optional icon |
| `StatusBadge` (`StatusTone`) | An icon and a word on the tint of its side: `here`, `share`, `conflict`, `quiet`. Never colour alone |
| `FilterChips` | One filter of several: toggle buttons (`aria-pressed`) with counts |
| `ProgressBar` | `role="progressbar"` with value, max and a detail line; without a value it says "working" |
| `Banner` | `info`, `warning`, `error` (with `alertIcon`), optionally dismissible; warnings and errors are `role="alert"`, info `role="status"` |
| `Dialog` | Modal (`dialog` or `alertdialog`): focus moves in, is trapped, and returns on close; Esc closes; the safe action first, the main one last |
| `TextField`, `TextArea`, `Checkbox` | Labelled fields with an error line (`aria-invalid`), a hint and a character count (`maxLength`); `onEnter` for one-line fields |
| `Tabs` | `role="tablist"` with arrow keys, optional icon and count per tab |

Sizes: controls have 8 px corners (`--control-radius`), cards `--radius`; the system font at 15 px;
secondary text `--text-small` (0.85 rem).

## Tokens (`styles.css`)

`--bg`, `--surface`, `--surface-2`, `--text`, `--muted`, `--border`, `--accent`, `--danger`,
`--folder`, `--mono`, … in light and dark (`prefers-color-scheme`, or `data-theme` on `<html>`),
plus `--icon-accent`, `--icon-ink` and `--icon-conflict` for the icons, and:

- `--control-radius`, `--text-small`, `--on-accent`, `--on-danger`, `--danger-soft`, `--backdrop`;
- the **status colours**, a text colour on its tint, each pair at least 4.5:1 in both themes
  (`tokens.spec.ts` computes the ratios): `--status-here` / `--status-here-soft` (amber),
  `--status-share` / `--status-share-soft` (the accent's family on `--accent-soft`),
  `--status-conflict` / `--status-conflict-soft` (`--danger`), `--status-quiet` /
  `--status-quiet-soft` (muted on `--surface-2`: synced, skipped, ignored);
- `--diff-add` / `--diff-add-soft`, `--diff-remove` / `--diff-remove-soft` for line diffs.

| Pair | Light | Ratio | Dark | Ratio |
|---|---|---|---|---|
| here | `#8a5a00` on `#fcf2d9` | 5.32 | `#e3b341` on `#33280f` | 7.44 |
| share | `#245fd0` on `#e8f0fd` | 5.06 | `#6ea0ff` on `#1b2a45` | 5.56 |
| conflict | `#c2410c` on `#fdeee6` | 4.57 | `#fb923c` on `#3a2216` | 6.53 |
| quiet | `#5d6673` on `#f1f3f6` | 5.23 | `#98a2b0` on `#1e232b` | 6.11 |
| diff add | `#176b34` on `#e6f6ea` | 5.87 | `#6fd08a` on `#14301d` | 7.53 |

The light share text is a shade darker than `--accent` (`#2f6fe4` on `--accent-soft` is 4.06:1).

An app's CSS takes every colour, radius, shadow and font from these tokens; `mysync-local-site`
has a test that fails on a literal.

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
