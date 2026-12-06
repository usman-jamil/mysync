import { FAVICON_DATA_URL, LogoMark } from '@mysync/site-icons';
import type { ReactNode } from 'react';

export interface WordmarkProps {
  /** The mark's size in pixels; the text follows the surrounding font size. */
  size?: number;
  /** After the name, e.g. a version (`0.19.1`). */
  children?: ReactNode;
  className?: string;
}

/** The mark and "mysync" in the monospaced face, as the iconography sheet sets them. */
export function Wordmark({ size = 16, children, className }: WordmarkProps) {
  return (
    <span className={className ? `wordmark ${className}` : 'wordmark'}>
      <LogoMark size={size} strokeWidth={size > 16 ? 1.75 : undefined} />
      <span className="wordmark-name">mysync</span>
      {children === undefined ? null : <span className="wordmark-extra">{children}</span>}
    </span>
  );
}

/**
 * The mysync favicon. React puts the <link> into <head>. A `data:` URL, so it makes no request
 * and a CSP with `img-src data:` allows it.
 */
export function Favicon() {
  return <link rel="icon" type="image/svg+xml" href={FAVICON_DATA_URL} />;
}
