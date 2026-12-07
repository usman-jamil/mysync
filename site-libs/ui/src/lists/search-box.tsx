import { Icon, searchIcon } from '@mysync/site-icons';
import type { KeyboardEvent, Ref } from 'react';

export interface SearchBoxProps {
  value: string;
  onChange: (value: string) => void;
  /** The field's label and placeholder (`Search all files`). */
  label: string;
  inputRef?: Ref<HTMLInputElement>;
  onKeyDown?: (event: KeyboardEvent<HTMLInputElement>) => void;
}

/** The search field of a file list, with the magnifier inside it. */
export function SearchBox({ value, onChange, label, inputRef, onKeyDown }: SearchBoxProps) {
  return (
    <label className="search">
      <Icon icon={searchIcon} />
      <span className="visually-hidden">{label}</span>
      <input
        ref={inputRef}
        type="search"
        placeholder={label}
        value={value}
        onChange={(event) => onChange(event.target.value)}
        onKeyDown={onKeyDown}
        autoComplete="off"
        spellCheck={false}
      />
    </label>
  );
}
