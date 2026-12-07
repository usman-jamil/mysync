import { Icon, type IconDefinition } from '@mysync/site-icons';
import { type KeyboardEvent, useRef } from 'react';

export interface Tab<Value extends string> {
  value: Value;
  label: string;
  icon?: IconDefinition;
  count?: number;
}

export interface TabsProps<Value extends string> {
  tabs: readonly Tab<Value>[];
  value: Value;
  onChange: (value: Value) => void;
  label: string;
  /** The id of the panel the tabs control (`aria-controls`). */
  panelId?: string;
}

/** A segmented row of tabs: one selected, ←/→ (and Home/End) move between them. */
export function Tabs<Value extends string>({ tabs, value, onChange, label, panelId }: TabsProps<Value>) {
  const list = useRef<HTMLDivElement>(null);

  const onKeyDown = (event: KeyboardEvent<HTMLDivElement>) => {
    const index = tabs.findIndex((tab) => tab.value === value);
    let next = -1;
    if (event.key === 'ArrowRight') next = (index + 1) % tabs.length;
    else if (event.key === 'ArrowLeft') next = (index - 1 + tabs.length) % tabs.length;
    else if (event.key === 'Home') next = 0;
    else if (event.key === 'End') next = tabs.length - 1;
    if (next < 0) return;
    event.preventDefault();
    onChange(tabs[next].value);
    list.current?.querySelectorAll<HTMLElement>('[role="tab"]')[next]?.focus();
  };

  return (
    <div ref={list} className="tabs" role="tablist" aria-label={label} onKeyDown={onKeyDown}>
      {tabs.map((tab) => {
        const selected = tab.value === value;
        return (
          <button
            key={tab.value}
            type="button"
            role="tab"
            className="tab"
            aria-selected={selected}
            aria-controls={panelId}
            tabIndex={selected ? 0 : -1}
            onClick={() => onChange(tab.value)}
          >
            {tab.icon ? <Icon icon={tab.icon} size={16} /> : null}
            <span>{tab.label}</span>
            {tab.count === undefined ? null : <span className="count">{tab.count.toLocaleString()}</span>}
          </button>
        );
      })}
    </div>
  );
}
