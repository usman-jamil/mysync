import { readFileSync } from 'node:fs';
import { join } from 'node:path';

// The status colours are text on a soft tint; each pair must read at 4.5:1 or better in both
// themes (WCAG AA for normal text). The values come from styles.css itself.

const css = readFileSync(join(__dirname, 'styles.css'), 'utf8');

function block(selector: string): Record<string, string> {
  const start = css.indexOf(selector);
  if (start < 0) throw new Error(`No ${selector} block`);
  const open = css.indexOf('{', start);
  const close = css.indexOf('}', open);
  const tokens: Record<string, string> = {};
  for (const match of css.slice(open + 1, close).matchAll(/(--[\w-]+):\s*([^;]+);/g)) tokens[match[1]] = match[2].trim();
  return tokens;
}

const light = block(':root {');
const darkMedia = block(":root:not([data-theme='light'])");
const darkChosen = block(":root[data-theme='dark']");
const dark = { ...light, ...darkChosen };

function resolve(tokens: Record<string, string>, name: string): string {
  let value = tokens[name];
  for (let i = 0; i < 5 && value?.startsWith('var('); i++) value = tokens[value.slice(4, -1).trim()];
  if (!value || !/^#[0-9a-f]{6}$/i.test(value)) throw new Error(`${name} is not a colour: ${value}`);
  return value;
}

function luminance(hex: string): number {
  const [r, g, b] = [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16) / 255).map((v) => (v <= 0.03928 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

export function contrast(a: string, b: string): number {
  const [hi, lo] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (hi + 0.05) / (lo + 0.05);
}

const pairs = [
  ['--status-here', '--status-here-soft'],
  ['--status-share', '--status-share-soft'],
  ['--status-conflict', '--status-conflict-soft'],
  ['--status-quiet', '--status-quiet-soft'],
  ['--diff-add', '--diff-add-soft'],
  ['--diff-remove', '--diff-remove-soft'],
  ['--on-accent', '--accent'],
  ['--on-danger', '--danger'],
] as const;

describe('the status colours', () => {
  it.each(pairs)('%s on %s reads at 4.5:1 or better in light', (text, background) => {
    expect(contrast(resolve(light, text), resolve(light, background))).toBeGreaterThanOrEqual(4.5);
  });

  it.each(pairs)('%s on %s reads at 4.5:1 or better in dark', (text, background) => {
    expect(contrast(resolve(dark, text), resolve(dark, background))).toBeGreaterThanOrEqual(4.5);
  });

  it('are the same in dark whether the system or the viewer chose it', () => {
    expect(darkMedia).toEqual(darkChosen);
  });

  it('follow the brief: share is the accent tint, conflict the danger colour, the quiet ones muted on surface-2', () => {
    expect(light['--status-share-soft']).toBe('var(--accent-soft)');
    expect(dark['--status-share']).toBe(dark['--accent']);
    expect(light['--status-conflict']).toBe('var(--danger)');
    expect(light['--status-quiet']).toBe('var(--muted)');
    expect(light['--status-quiet-soft']).toBe('var(--surface-2)');
  });
});
