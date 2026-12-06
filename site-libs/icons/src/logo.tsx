// The mysync mark: a folder with two arrows, one up and one down (one folder, two directions).
// From assets/logo/*.svg; logo.spec.tsx checks these shapes against those files.

import { ICON_ACCENT, ICON_INK } from './icon';

/** The folder outline: its tab is a 45° step. */
export const LOGO_FOLDER = 'M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z';
/** The two arrows, up and down, with their heads. */
export const LOGO_ARROWS = 'M9.5 16.5V10M7.5 12l2-2 2 2M14.5 10v6.5M12.5 14.5l2 2 2-2';
/** At favicon size the arrowheads drop: two strokes. */
export const LOGO_ARROWS_SMALL = 'M9.5 16.5V10M14.5 10v6.5';

/** The stroke for a size, as the sheet draws the mark: 2.75 at 16 px, 2.25 at 32, 2 at 48, 1.5 when large. */
export function logoStrokeWidth(size: number): number {
  if (size <= 16) return 2.75;
  if (size <= 32) return 2.25;
  if (size <= 48) return 2;
  return 1.5;
}

export interface LogoMarkProps {
  /** Pixels, square. At 16 px or less the arrowheads drop. */
  size?: number;
  /**
   * `color` (the default): the folder in `--icon-accent` (#2f6fe4), the arrows in `--icon-ink`
   * (`currentColor`), which gives the sheet's light and dark marks from a theme's colours.
   * `mono`: everything in `currentColor`.
   */
  tone?: 'color' | 'mono';
  /** Overrides the size's stroke (the wordmark draws it at 1.75). */
  strokeWidth?: number;
  className?: string;
  /** Says "mysync" (or this) to a screen reader. Without it the mark is decorative. */
  title?: string;
}

export function LogoMark({ size = 24, tone = 'color', strokeWidth, className, title }: LogoMarkProps) {
  const color = tone === 'color';
  return (
    <svg
      className={className ? `logo-mark ${className}` : 'logo-mark'}
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth={strokeWidth ?? logoStrokeWidth(size)}
      strokeLinecap="round"
      strokeLinejoin="round"
      role={title ? 'img' : undefined}
      aria-label={title}
      aria-hidden={title ? undefined : true}
      focusable="false"
    >
      <path d={LOGO_FOLDER} style={color ? { stroke: ICON_ACCENT } : undefined} />
      <path d={size <= 16 ? LOGO_ARROWS_SMALL : LOGO_ARROWS} style={color ? { stroke: ICON_INK } : undefined} />
    </svg>
  );
}

/** The filled tile (an app icon or avatar): a white folder on the accent, the arrows cut out in the accent. */
export function AppIcon({ size = 64, className, title }: { size?: number; className?: string; title?: string }) {
  return (
    <svg
      className={className ? `app-icon ${className}` : 'app-icon'}
      viewBox="-3.5 -3.5 31 31"
      width={size}
      height={size}
      fill="none"
      stroke="#ffffff"
      strokeWidth={1.6}
      strokeLinecap="round"
      strokeLinejoin="round"
      role={title ? 'img' : undefined}
      aria-label={title}
      aria-hidden={title ? undefined : true}
      focusable="false"
    >
      <rect x="-3.5" y="-3.5" width="31" height="31" rx="7" fill="#2f6fe4" stroke="none" />
      <path d={LOGO_FOLDER} fill="#ffffff" />
      <path d={LOGO_ARROWS} stroke="#2f6fe4" />
    </svg>
  );
}

/** assets/logo/favicon.svg, exactly: fixed colours, since a browser tab has no theme. */
export const FAVICON_SVG =
  '<svg xmlns="http://www.w3.org/2000/svg" width="16" height="16" viewBox="0 0 24 24" fill="none" stroke="#2f6fe4" stroke-width="2.75" stroke-linecap="round" stroke-linejoin="round">' +
  `<path d="${LOGO_FOLDER}"/><path d="${LOGO_ARROWS_SMALL}"/></svg>`;

/** The favicon as a `data:` URL: no request, so it is allowed by a CSP with `img-src data:`. */
export const FAVICON_DATA_URL = `data:image/svg+xml,${encodeURIComponent(FAVICON_SVG)}`;
