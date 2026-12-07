import { Icon, type IconDefinition } from '@mysync/site-icons';
import type { ReactNode } from 'react';

/**
 * Which side a status is about: `here` (this folder, amber), `share` (the share, the accent),
 * `conflict` (both sides), `quiet` (in sync, skipped, ignored).
 */
export type StatusTone = 'here' | 'share' | 'conflict' | 'quiet';

export interface StatusBadgeProps {
  tone: StatusTone;
  /** Never colour alone: every status has an icon and a word. */
  icon: IconDefinition;
  children: ReactNode;
}

/** A status as a word with its icon, on the tint of its side. */
export function StatusBadge({ tone, icon, children }: StatusBadgeProps) {
  return (
    <span className={`status-badge ${tone}`}>
      <Icon icon={icon} size={14} />
      <span>{children}</span>
    </span>
  );
}
