import { checkIcon, copyIcon, Icon } from '@mysync/site-icons';
import { useCopy } from './use-copy';

export interface CopyButtonProps {
  text: string;
  /** What it copies, for screen readers and the tooltip (`Copy the SHA-256 of a.txt`). */
  label: string;
  /** `small`: the 28 px button of a table row. */
  className?: string;
}

/** An icon button that copies text and shows a tick for a moment. */
export function CopyButton({ text, label, className }: CopyButtonProps) {
  const [copied, copy] = useCopy();
  const size = className?.split(' ').includes('small') ? 16 : 20;
  return (
    <button
      type="button"
      className={className ? `icon-button ${className}` : 'icon-button'}
      onClick={() => copy(text)}
      aria-label={copied ? 'Copied' : label}
      title={copied ? 'Copied' : label}
    >
      {copied ? <Icon icon={checkIcon} size={size} tone="duotone" /> : <Icon icon={copyIcon} size={size} />}
    </button>
  );
}
