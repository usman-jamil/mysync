import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';
import { bindingFor, KEYS, keyLabel, WITHOUT_KEYS } from './keys';

/** The keys of a C# `Dictionary<string, string>` initialiser: `["Name"] = "…"`. */
function membersOf(file: string): string[] {
  const text = readFileSync(resolve(__dirname, '../../../..', file), 'utf8');
  return [...text.matchAll(/\["([A-Za-z]+)"\]\s*=/g)].map((match) => match[1]);
}

describe('the key table', () => {
  const tui = membersOf('libs/mysync/tui/TuiParity.cs');
  const host = membersOf('libs/mysync/local-site-host/Hosting/LocalSiteParity.cs');
  const reached = new Set([...KEYS.flatMap((binding) => (binding.session ? [binding.session] : [])), ...Object.keys(WITHOUT_KEYS)]);

  it('reaches every session capability mysync tui does', () => {
    expect(tui.length).toBeGreaterThan(15);
    expect(tui.filter((member) => !reached.has(member))).toEqual([]);
  });

  it('names only capabilities the TUI and the server both have', () => {
    expect([...reached].filter((member) => !tui.includes(member))).toEqual([]);
    expect([...reached].filter((member) => !host.includes(member))).toEqual([]);
    expect(new Set(tui)).toEqual(new Set(host));
  });

  it('has the TUI’s keys', () => {
    expect(bindingFor('r', 'files')?.action).toBe('rescan');
    expect(bindingFor('s', 'files')?.action).toBe('sync');
    expect(bindingFor('c', 'files')?.action).toBe('conflicts');
    expect(bindingFor('P', 'files')?.action).toBe('publications');
    expect(bindingFor('n', 'files')?.action).toBe('notes');
    expect(bindingFor('g', 'files')?.action).toBe('get');
    expect(bindingFor('/', 'files')?.action).toBe('search');
    expect(bindingFor('?', 'notes')?.action).toBe('help');
    expect(bindingFor('Escape', 'conflicts')?.action).toBe('back');
  });

  it('lets a screen’s own key win over a global one', () => {
    expect(bindingFor('n', 'publications')?.action).toBe('publish');
    expect(bindingFor('r', 'notes')?.action).toBe('reload');
    expect(bindingFor('d', 'conflicts')?.action).toBe('diff');
    expect(bindingFor('d', 'notes')?.action).toBe('delete-note');
    expect(bindingFor('m', 'files')).toBeUndefined();
  });

  it('never binds one key twice on one screen', () => {
    const seen = new Set<string>();
    for (const binding of KEYS) {
      for (const key of binding.keys) {
        const id = `${binding.screen ?? '*'}:${key}`;
        expect(seen.has(id), id).toBe(false);
        seen.add(id);
      }
    }
  });

  it('writes keys as the help list shows them', () => {
    expect(keyLabel('ArrowDown')).toBe('↓');
    expect(keyLabel('Escape')).toBe('Esc');
    expect(keyLabel('P')).toBe('P');
  });
});
