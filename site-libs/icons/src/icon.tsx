// One component draws every icon in the set, so the construction rules live in one place:
// a 24 × 24 grid, round caps and joins, no fills, and a stroke that thickens at small sizes.

/** One drawn element of an icon, in the 24 × 24 grid. */
export type IconElement =
  | { kind: 'path'; d: string; action?: true }
  | { kind: 'circle'; cx: number; cy: number; r: number; action?: true }
  | { kind: 'ellipse'; cx: number; cy: number; rx: number; ry: number; action?: true };

/**
 * An icon: its elements in drawing order. `action` marks the part that moves (the arrow, the
 * plus, the tick): drawn in the accent colour by a duotone icon, in the ink colour otherwise.
 */
export interface IconDefinition {
  /** A stable, kebab-case name (`sync`, `folder`). */
  name: string;
  elements: readonly IconElement[];
  /** Drawn entirely in the conflict colour as a duotone: mysync never overwrites, it stops and shows you. */
  conflict?: true;
}

/** An icon that stands for a mysync command. */
export interface CommandIconDefinition extends IconDefinition {
  /** What it shows, in words (`Push from server`). */
  label: string;
  /** The command or concept it stands for (`mysync push`). */
  command: string;
}

export type IconTone = 'mono' | 'duotone';

export interface IconProps {
  icon: IconDefinition;
  /** Pixels, square. Also picks the stroke: 2.25 at 16 px or less, 1.5 at 48 px or more, else 1.75. */
  size?: number;
  /**
   * `mono` (the default): everything in `currentColor`. `duotone`: the object in `--icon-ink`
   * (default `currentColor`) and the action part in `--icon-accent` (default #2f6fe4); a conflict
   * icon entirely in `--icon-conflict` (default #c2410c).
   */
  tone?: IconTone;
  className?: string;
  /** Says what the icon means to a screen reader. Without it the icon is decorative (`aria-hidden`). */
  title?: string;
}

export const ICON_ACCENT = 'var(--icon-accent, #2f6fe4)';
export const ICON_INK = 'var(--icon-ink, currentColor)';
export const ICON_CONFLICT = 'var(--icon-conflict, #c2410c)';

/** The stroke for a size: thicker when small so it stays legible, thinner when large (the construction sheet). */
export function iconStrokeWidth(size: number): number {
  if (size <= 16) return 2.25;
  if (size >= 48) return 1.5;
  return 1.75;
}

/** An icon of the set as inline SVG: no image requests, so it works under the strictest CSP. */
export function Icon({ icon, size = 20, tone = 'mono', className, title }: IconProps) {
  const duotone = tone === 'duotone';
  const ink = duotone ? (icon.conflict ? ICON_CONFLICT : ICON_INK) : undefined;
  return (
    <svg
      className={className ? `icon ${className}` : 'icon'}
      viewBox="0 0 24 24"
      width={size}
      height={size}
      fill="none"
      stroke="currentColor"
      strokeWidth={iconStrokeWidth(size)}
      strokeLinecap="round"
      strokeLinejoin="round"
      data-icon={icon.name}
      role={title ? 'img' : undefined}
      aria-label={title}
      aria-hidden={title ? undefined : true}
      focusable="false"
      style={ink ? { stroke: ink } : undefined}
    >
      {icon.elements.map((element, i) => (
        <IconShape key={i} element={element} stroke={duotone && element.action && !icon.conflict ? ICON_ACCENT : undefined} />
      ))}
    </svg>
  );
}

function IconShape({ element, stroke }: { element: IconElement; stroke: string | undefined }) {
  const style = stroke ? { stroke } : undefined;
  switch (element.kind) {
    case 'path':
      return <path d={element.d} style={style} />;
    case 'circle':
      return <circle cx={element.cx} cy={element.cy} r={element.r} style={style} />;
    case 'ellipse':
      return <ellipse cx={element.cx} cy={element.cy} rx={element.rx} ry={element.ry} style={style} />;
  }
}
