export interface FilterChip<Value extends string> {
  value: Value;
  label: string;
  count?: number;
}

export interface FilterChipsProps<Value extends string> {
  chips: readonly FilterChip<Value>[];
  value: Value;
  onChange: (value: Value) => void;
  /** The group's accessible name (`Show`). */
  label: string;
}

/** One filter of several, each a toggle button with its count; the chosen one filled. */
export function FilterChips<Value extends string>({ chips, value, onChange, label }: FilterChipsProps<Value>) {
  return (
    <div className="filter-chips" role="group" aria-label={label}>
      {chips.map((chip) => (
        <button key={chip.value} type="button" className="filter-chip" aria-pressed={chip.value === value} onClick={() => onChange(chip.value)}>
          <span>{chip.label}</span>
          {chip.count === undefined ? null : <span className="count">{chip.count.toLocaleString()}</span>}
        </button>
      ))}
    </div>
  );
}
