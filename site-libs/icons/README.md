# @mysync/site-icons

The mysync iconography as React components and as the original SVG files, for every mysync web
app (`apps/mysync-site`, `apps/mysync-local-site`). Nx project `site-icons`, tags `stack:mysync`, `type:web-lib`.

## Contents

| Path | What |
|---|---|
| `assets/icons/<name>.svg`, `<name>-mono.svg` | The command icons as drawn (duotone and one-colour), unchanged from the iconography sheet |
| `assets/logo/*.svg` | The mark (light, dark, mono), the app tile and the 16 px favicon |
| `src/icon.tsx` | `Icon`: draws any `IconDefinition` as inline SVG; `iconStrokeWidth(size)` |
| `src/command-icons.ts` | One definition per command (`syncIcon`, `pushIcon`, …), with `label` and `command`; `commandIcons` |
| `src/ui-icons.ts` | Interface icons in the same construction (folder, file, download, copy, check, search, terminal, alert, sun, moon, monitor; for the page of `mysync web` also rescan, close, delete, add, arrow up, arrow down, minus, quit, info); `uiIcons` |
| `src/logo.tsx` | `LogoMark`, `AppIcon`, `FAVICON_SVG`, `FAVICON_DATA_URL` |

## Construction

24 × 24 grid, 2 px safe area, round caps and joins, no fills. Stroke 1.75, 2.25 at 16 px or less,
1.5 at 48 px or more. Duotone: the object in ink, the part that acts (`action: true`) in the
accent; a `conflict` icon entirely in the conflict colour.

## Usage

```tsx
import { Icon, pushIcon, LogoMark } from '@mysync/site-icons';

<Icon icon={pushIcon} />                          // mono, currentColor, 20 px
<Icon icon={pushIcon} size={24} tone="duotone" title="Push" />
<LogoMark size={32} title="mysync" />
```

Colours come from CSS variables, with the sheet's values as fallbacks:

| Variable | Default | Used for |
|---|---|---|
| `--icon-ink` | `currentColor` | the object (duotone), the logo's arrows |
| `--icon-accent` | `#2f6fe4` | the action part, the logo's folder |
| `--icon-conflict` | `#c2410c` | conflict icons |

`@mysync/site-ui` sets them from its theme (accent and danger), so they follow light and dark.

**Inline SVG only.** The publication page's CSP allows no image or font files, so nothing here is
loaded by URL; the favicon is a `data:` URL (`img-src data:`). Colours are set through React's
`style` prop, which the CSP allows.

Interface icons are small, generic glyphs with no drawn files. An icon that stands for a mysync
**command** (publish, sync, push, …) is a command icon, drawn on the iconography sheet first: don't
invent one as an interface icon.

## Adding an icon

1. Put the drawn SVG in `assets/icons/` (`<name>.svg` and `<name>-mono.svg`) or `assets/logo/`.
2. Add its definition to `command-icons.ts` (or `ui-icons.ts`, which has no files), marking the
   accent parts `action: true`, and add it to the list.
3. `nx test site-icons`: the specs check every definition against both files, element for element,
   and that every file has a definition.
