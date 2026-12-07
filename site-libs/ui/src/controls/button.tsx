import { Icon, type IconDefinition } from '@mysync/site-icons';
import type { ButtonHTMLAttributes, ReactNode, Ref } from 'react';

export type ButtonVariant = 'primary' | 'secondary' | 'quiet' | 'destructive';

export interface ButtonProps extends Omit<ButtonHTMLAttributes<HTMLButtonElement>, 'className'> {
  /** `secondary` by default. One `primary` per view: the thing most people came to do. */
  variant?: ButtonVariant;
  /** Drawn before the text (16 px; duotone on secondary and quiet buttons). */
  icon?: IconDefinition;
  /** Working on it: disabled, a spinner in place of the icon, `aria-busy`. */
  busy?: boolean;
  small?: boolean;
  className?: string;
  children: ReactNode;
  ref?: Ref<HTMLButtonElement>;
}

/** A button with words: primary, secondary, quiet or destructive. */
export function Button({ variant = 'secondary', icon, busy = false, small = false, className, disabled, type = 'button', children, ...rest }: ButtonProps) {
  const classes = ['button', variant, small ? 'small' : undefined, className].filter(Boolean).join(' ');
  const tone = variant === 'secondary' || variant === 'quiet' ? 'duotone' : 'mono';
  return (
    <button {...rest} type={type} className={classes} disabled={disabled || busy} aria-busy={busy || undefined}>
      {busy ? <span className="spinner" aria-hidden="true" /> : icon ? <Icon icon={icon} size={16} tone={tone} /> : null}
      <span>{children}</span>
    </button>
  );
}
