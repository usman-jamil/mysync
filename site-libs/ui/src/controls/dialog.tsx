import { Icon, type IconDefinition } from '@mysync/site-icons';
import { type KeyboardEvent, type ReactNode, useEffect, useId, useRef } from 'react';

export interface DialogProps {
  title: ReactNode;
  icon?: IconDefinition;
  /** Esc, the backdrop and the safe action call it. */
  onClose: () => void;
  children: ReactNode;
  /**
   * The buttons, the safe one (Cancel) first and the main one last, as the platform guidelines
   * place them at the right.
   */
  actions: ReactNode;
  wide?: boolean;
  /** `alertdialog` for a confirmation. */
  role?: 'dialog' | 'alertdialog';
}

const FOCUSABLE = 'a[href], button:not([disabled]), input:not([disabled]), textarea:not([disabled]), select:not([disabled]), [tabindex]:not([tabindex="-1"])';

/**
 * A modal card: focus moves into it (its first field, else its first button), Tab stays inside,
 * Esc closes, and focus returns to what had it before.
 */
export function Dialog({ title, icon, onClose, children, actions, wide = false, role = 'dialog' }: DialogProps) {
  const titleId = useId();
  const card = useRef<HTMLDivElement>(null);
  const close = useRef(onClose);
  close.current = onClose;

  useEffect(() => {
    const previous = document.activeElement instanceof HTMLElement ? document.activeElement : null;
    const node = card.current;
    const field = node?.querySelector<HTMLElement>('input:not([disabled]):not([readonly]), textarea:not([disabled])');
    (field ?? node?.querySelector<HTMLElement>(FOCUSABLE) ?? node)?.focus();
    return () => previous?.focus();
  }, []);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    if (event.key === 'Escape') {
      event.stopPropagation();
      event.preventDefault();
      close.current();
      return;
    }
    if (event.key !== 'Tab' || !card.current) return;
    const focusable = [...card.current.querySelectorAll<HTMLElement>(FOCUSABLE)];
    if (focusable.length === 0) {
      event.preventDefault();
      return;
    }
    const first = focusable[0];
    const last = focusable[focusable.length - 1];
    if (event.shiftKey && document.activeElement === first) {
      event.preventDefault();
      last.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first.focus();
    }
  };

  return (
    <div className="dialog-backdrop" onMouseDown={(event) => event.target === event.currentTarget && close.current()}>
      <div ref={card} className={wide ? 'dialog wide' : 'dialog'} role={role} aria-modal="true" aria-labelledby={titleId} tabIndex={-1} onKeyDown={onKeyDown}>
        <h2 id={titleId}>
          {icon ? <Icon icon={icon} tone="duotone" /> : null}
          {title}
        </h2>
        {children}
        <div className="dialog-actions">{actions}</div>
      </div>
    </div>
  );
}
