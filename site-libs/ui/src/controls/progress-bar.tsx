import type { ReactNode } from 'react';

export interface ProgressBarProps {
  /** Done so far, in the same unit as `max`. Leave it out while the total isn't known. */
  value?: number;
  max?: number;
  /** The bar's accessible name (`Uploading`). */
  label: string;
  /** Shown left above the bar; defaults to `label`. */
  title?: ReactNode;
  /** Shown right above the bar (`3 of 12 files · 4.1 MB/s`); also its `aria-valuetext`. */
  detail?: string;
}

/** A bar that fills from left to right, `role="progressbar"`; without a value it moves to say "working". */
export function ProgressBar({ value, max = 100, label, title, detail }: ProgressBarProps) {
  const known = value !== undefined && max > 0;
  const fraction = known ? Math.min(1, Math.max(0, value / max)) : 0;
  return (
    <div className={known ? 'progress' : 'progress indeterminate'}>
      <div className="progress-label">
        <strong>{title ?? label}</strong>
        {detail === undefined ? null : <span>{detail}</span>}
      </div>
      <div
        className="progress-track"
        role="progressbar"
        aria-label={label}
        aria-valuemin={known ? 0 : undefined}
        aria-valuemax={known ? max : undefined}
        aria-valuenow={known ? Math.min(max, Math.max(0, value)) : undefined}
        aria-valuetext={detail}
      >
        <div className="progress-fill" style={known ? { transform: `scaleX(${fraction})` } : undefined} />
      </div>
    </div>
  );
}
