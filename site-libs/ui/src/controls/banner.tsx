import { alertIcon, closeIcon, Icon, infoIcon } from '@mysync/site-icons';
import type { ReactNode } from 'react';

export type BannerTone = 'info' | 'warning' | 'error';

export interface BannerProps {
  tone: BannerTone;
  children: ReactNode;
  /** Shows a close button. */
  onDismiss?: () => void;
}

/** A message across the content: info (the accent), warning (amber) or error (the conflict colour). */
export function Banner({ tone, children, onDismiss }: BannerProps) {
  return (
    <div className={`banner ${tone}`} role={tone === 'info' ? 'status' : 'alert'}>
      <Icon icon={tone === 'info' ? infoIcon : alertIcon} size={18} />
      <div className="banner-body">{children}</div>
      {onDismiss ? (
        <button type="button" className="icon-button small" onClick={onDismiss} aria-label="Dismiss" title="Dismiss">
          <Icon icon={closeIcon} size={16} />
        </button>
      ) : null}
    </div>
  );
}
