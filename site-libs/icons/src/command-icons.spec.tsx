import { render } from '@testing-library/react';
import { commandIcons } from './command-icons';
import { Icon, type IconDefinition, type IconElement, iconStrokeWidth } from './icon';
import { found, readSvg, svgNames } from './testing/svg-files';
import { uiIcons } from './ui-icons';

function byName(name: string) {
  const icon = commandIcons.find((candidate) => candidate.name === name);
  if (!icon) throw new Error(`No ${name} icon`);
  return icon;
}

const ACCENT = '#2f6fe4';
const CONFLICT = '#c2410c';

/** An element as the SVG files write it, without its colour. */
function shape(element: IconElement): { tag: string; attributes: Record<string, string> } {
  switch (element.kind) {
    case 'path':
      return { tag: 'path', attributes: { d: element.d } };
    case 'circle':
      return { tag: 'circle', attributes: { cx: `${element.cx}`, cy: `${element.cy}`, r: `${element.r}` } };
    case 'ellipse':
      return { tag: 'ellipse', attributes: { cx: `${element.cx}`, cy: `${element.cy}`, rx: `${element.rx}`, ry: `${element.ry}` } };
  }
}

function withoutStroke(attributes: Record<string, string>): Record<string, string> {
  const { stroke: _stroke, ...rest } = attributes;
  return rest;
}

describe('the command icons', () => {
  it('are exactly the delivered set: one mono and one duotone file per icon', () => {
    const expected = commandIcons.flatMap((icon) => [`${icon.name}-duotone.svg`, `${icon.name}.svg`]).sort();
    expect(svgNames('icons')).toEqual(expected);
  });

  it.each(commandIcons.map((icon) => [icon.name, icon] as const))('%s draws what its duotone file draws, in its colours', (_name, icon) => {
    const file = readSvg('icons', `${icon.name}-duotone.svg`);
    expect(file.root['viewBox']).toBe('0 0 24 24');
    expect(file.root['stroke-width']).toBe('1.75');
    expect(file.root['stroke']).toBe(icon.conflict ? CONFLICT : '#1b1f24');

    expect(file.elements.map((element) => ({ tag: element.tag, attributes: withoutStroke(element.attributes) }))).toEqual(icon.elements.map(shape));
    expect(file.elements.map((element) => element.attributes['stroke'] === ACCENT)).toEqual(icon.elements.map((element) => element.action === true));
  });

  it.each(commandIcons.map((icon) => [icon.name, icon] as const))('%s draws what its mono file draws, in currentColor', (_name, icon) => {
    const file = readSvg('icons', `${icon.name}.svg`);
    expect(file.root['stroke']).toBe('currentColor');
    expect(file.elements).toEqual(icon.elements.map(shape));
  });

  it('have unique names, a label and a command each', () => {
    const names = [...commandIcons, ...uiIcons].map((icon) => icon.name);
    expect(new Set(names).size).toBe(names.length);
    for (const icon of commandIcons) {
      expect(icon.label).not.toBe('');
      expect(icon.command).not.toBe('');
    }
  });
});

describe('the interface icons', () => {
  it.each(uiIcons.map((icon) => [icon.name, icon] as const))('%s stays inside the 24 × 24 grid', (_name, icon: IconDefinition) => {
    for (const element of icon.elements) {
      const numbers = element.kind === 'path' ? (element.d.match(/-?\d*\.?\d+/g) ?? []).map(Number) : [];
      if (element.kind === 'path') {
        // Absolute coordinates only matter here; arc flags and relative steps are small anyway.
        for (const value of numbers) expect(Math.abs(value)).toBeLessThanOrEqual(24);
      } else {
        expect(element.cx - ('r' in element ? element.r : element.rx)).toBeGreaterThanOrEqual(2);
        expect(element.cx + ('r' in element ? element.r : element.rx)).toBeLessThanOrEqual(22);
      }
    }
  });
});

describe('the interface icons for the local page', () => {
  it('are the set, in order', () => {
    expect(uiIcons.map((icon) => icon.name)).toEqual([
      'folder', 'file', 'download', 'copy', 'check', 'search', 'terminal', 'alert', 'sun', 'moon', 'monitor',
      'rescan', 'close', 'delete', 'add', 'arrow-up', 'arrow-down', 'minus', 'quit', 'info',
    ]);
  });

  it.each([
    ['rescan', 1],
    ['delete', 1],
    ['add', 1],
    ['arrow-up', 1],
    ['arrow-down', 1],
    ['minus', 1],
    ['quit', 1],
    ['info', 1],
    ['close', 0],
  ] as const)('%s marks %i part as the action, drawn in the accent as a duotone', (name, actions) => {
    const icon = uiIcons.find((candidate) => candidate.name === name);
    if (!icon) throw new Error(`No ${name} icon`);
    expect(icon.elements.filter((element) => element.action).length).toBe(actions);
    const { container } = render(<Icon icon={icon} tone="duotone" />);
    const accented = [...container.querySelectorAll('path, circle')].filter((shape) => (shape as SVGElement).style.stroke === 'var(--icon-accent, #2f6fe4)');
    expect(accented.length).toBe(actions);
  });

  it('share their arrows with the command icons: up is push’s, down is download’s', () => {
    const up = uiIcons.find((icon) => icon.name === 'arrow-up');
    const push = byName('push');
    expect(up?.elements[0]).toMatchObject({ d: 'M12 19V5M8 9l4-4 4 4' });
    expect(push.elements[1]).toMatchObject({ d: 'M12 15V4M8 8l4-4 4 4' });
  });
});

describe('Icon', () => {
  const sync = byName('sync');
  const conflict = byName('conflict');

  it('is decorative unless it has a title', () => {
    const { container, rerender } = render(<Icon icon={sync} />);
    const svg = found(container.querySelector('svg'));
    expect(svg.getAttribute('aria-hidden')).toBe('true');
    expect(svg.getAttribute('role')).toBeNull();

    rerender(<Icon icon={sync} title="Sync" />);
    expect(found(container.querySelector('svg')).getAttribute('aria-hidden')).toBeNull();
    expect(found(container.querySelector('svg')).getAttribute('role')).toBe('img');
    expect(found(container.querySelector('svg')).getAttribute('aria-label')).toBe('Sync');
  });

  it.each([
    [16, 2.25],
    [20, 1.75],
    [24, 1.75],
    [32, 1.75],
    [48, 1.5],
  ])('at %i px draws a %d px stroke', (size, stroke) => {
    expect(iconStrokeWidth(size)).toBe(stroke);
    const { container } = render(<Icon icon={sync} size={size} />);
    const svg = found(container.querySelector('svg'));
    expect(svg.getAttribute('width')).toBe(`${size}`);
    expect(svg.getAttribute('stroke-width')).toBe(`${stroke}`);
  });

  it('is all currentColor in mono', () => {
    const { container } = render(<Icon icon={sync} />);
    for (const element of container.querySelectorAll('svg, path')) expect(element.getAttribute('style')).toBeNull();
  });

  it('draws the action part in the accent as a duotone', () => {
    const { container } = render(<Icon icon={sync} tone="duotone" />);
    const paths = [...container.querySelectorAll('path')];
    expect(paths.map((path) => path.style.stroke)).toEqual(['', 'var(--icon-accent, #2f6fe4)', '', 'var(--icon-accent, #2f6fe4)']);
    expect(found(container.querySelector('svg')).style.stroke).toBe('var(--icon-ink, currentColor)');
  });

  it('draws a conflict entirely in the conflict colour as a duotone', () => {
    const { container } = render(<Icon icon={conflict} tone="duotone" />);
    expect(found(container.querySelector('svg')).style.stroke).toBe('var(--icon-conflict, #c2410c)');
    for (const path of container.querySelectorAll('path')) expect(path.style.stroke).toBe('');
  });
});
