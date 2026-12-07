// The design check: the page's CSS takes every colour, radius, shadow and font from
// @mysync/site-ui's tokens (CLAUDE.md §2, "Web libraries"). A literal here fails the tests.
import { readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const css = readFileSync(resolve(__dirname, '../src/styles.css'), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

/** Every `property: value` declaration. */
const declarations = [...css.matchAll(/([a-z-]+)\s*:\s*([^;{}]+);/g)].map((match) => ({ property: match[1], value: match[2].trim() }));

/** The literals a declaration may not hold. */
function problems(property: string, value: string): string[] {
  const found: string[] = [];
  if (/#[0-9a-f]{3,8}\b/i.test(value)) found.push('a hex colour');
  if (/\b(rgba?|hsla?|hwb|lab|lch|oklab|oklch|color)\(/i.test(value)) found.push('a colour function');
  if (/\b(white|black|red|green|blue|gray|grey|orange|yellow|purple|pink|silver|navy)\b/i.test(value)) found.push('a named colour');
  if (/radius$/.test(property) && !/^var\(--/.test(value) && value !== '0') found.push('a radius');
  if (property === 'box-shadow' && !/^(none|inset \d+px 0 0 var\(--[a-z-]+\))$/.test(value) && !/^var\(--/.test(value)) found.push('a shadow');
  if (property === 'font-family' && !/^var\(--[a-z-]+\)$/.test(value)) found.push('a font');
  if (property === 'font' && value !== 'inherit') found.push('a font');
  return found;
}

describe('the page’s CSS', () => {
  it('has declarations to check', () => {
    expect(declarations.length).toBeGreaterThan(100);
  });

  it('takes colours, radii, shadows and fonts only from site-ui tokens', () => {
    const bad = declarations.flatMap(({ property, value }) => problems(property, value).map((what) => `${property}: ${value} (${what})`));
    expect(bad).toEqual([]);
  });

  it.each([
    ['color: #fff', 'color', '#fff'],
    ['background: rgb(0 0 0)', 'background', 'rgb(0 0 0)'],
    ['border-color: white', 'border-color', 'white'],
    ['border-radius: 4px', 'border-radius', '4px'],
    ['box-shadow: 0 1px 2px x', 'box-shadow', '0 1px 2px var(--border)'],
    ['font-family: Inter', 'font-family', 'Inter, sans-serif'],
  ])('would catch %s', (_name, property, value) => {
    expect(problems(property, value)).not.toEqual([]);
  });
});
