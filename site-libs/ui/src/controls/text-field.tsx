import { type ReactNode, type Ref, useId } from 'react';

interface FieldProps {
  label: string;
  value: string;
  onChange?: (value: string) => void;
  /** Under the field, in red; also marks it `aria-invalid`. */
  error?: string;
  /** Under the field, quiet. */
  hint?: ReactNode;
  /** Shows `n / max` and stops typing there. */
  maxLength?: number;
  placeholder?: string;
  readOnly?: boolean;
  disabled?: boolean;
  required?: boolean;
}

function Footer({ id, error, hint, count, maxLength }: { id: string; error?: string; hint?: ReactNode; count: number; maxLength?: number }) {
  if (!error && hint === undefined && maxLength === undefined) return null;
  return (
    <div className="field-footer" id={id}>
      {error ? <span className="field-error">{error}</span> : hint === undefined ? null : <span className="field-hint">{hint}</span>}
      {maxLength === undefined ? null : (
        <span className="field-count">
          {count.toLocaleString()} / {maxLength.toLocaleString()}
        </span>
      )}
    </div>
  );
}

export interface TextFieldProps extends FieldProps {
  inputRef?: Ref<HTMLInputElement>;
  onEnter?: () => void;
}

/** A labelled one-line field, with an error line and an optional character count. */
export function TextField({ label, value, onChange, error, hint, maxLength, placeholder, readOnly, disabled, required, inputRef, onEnter }: TextFieldProps) {
  const id = useId();
  return (
    <div className="field">
      <label className="field-label" htmlFor={id}>
        {label}
      </label>
      <input
        id={id}
        ref={inputRef}
        value={value}
        onChange={(event) => onChange?.(event.target.value)}
        onKeyDown={(event) => {
          if (event.key === 'Enter' && onEnter) {
            event.preventDefault();
            onEnter();
          }
        }}
        maxLength={maxLength}
        placeholder={placeholder}
        readOnly={readOnly}
        disabled={disabled}
        required={required}
        aria-invalid={error ? true : undefined}
        aria-describedby={`${id}-footer`}
        autoComplete="off"
        spellCheck={false}
      />
      <Footer id={`${id}-footer`} error={error} hint={hint} count={value.length} maxLength={maxLength} />
    </div>
  );
}

export interface TextAreaProps extends FieldProps {
  rows?: number;
  textAreaRef?: Ref<HTMLTextAreaElement>;
}

/** A labelled text box of several lines, with an error line and an optional character count. */
export function TextArea({ label, value, onChange, error, hint, maxLength, placeholder, readOnly, disabled, required, rows = 5, textAreaRef }: TextAreaProps) {
  const id = useId();
  return (
    <div className="field">
      <label className="field-label" htmlFor={id}>
        {label}
      </label>
      <textarea
        id={id}
        ref={textAreaRef}
        rows={rows}
        value={value}
        onChange={(event) => onChange?.(event.target.value)}
        maxLength={maxLength}
        placeholder={placeholder}
        readOnly={readOnly}
        disabled={disabled}
        required={required}
        aria-invalid={error ? true : undefined}
        aria-describedby={`${id}-footer`}
      />
      <Footer id={`${id}-footer`} error={error} hint={hint} count={value.length} maxLength={maxLength} />
    </div>
  );
}

export interface CheckboxProps {
  label: ReactNode;
  checked: boolean;
  onChange: (checked: boolean) => void;
  disabled?: boolean;
}

/** A checkbox and its label. */
export function Checkbox({ label, checked, onChange, disabled }: CheckboxProps) {
  return (
    <label className="checkbox">
      <input type="checkbox" checked={checked} onChange={(event) => onChange(event.target.checked)} disabled={disabled} />
      <span>{label}</span>
    </label>
  );
}
