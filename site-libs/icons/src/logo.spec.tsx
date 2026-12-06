import { render } from '@testing-library/react';
import { AppIcon, FAVICON_DATA_URL, FAVICON_SVG, LOGO_ARROWS, LOGO_ARROWS_SMALL, LOGO_FOLDER, LogoMark, logoStrokeWidth } from './logo';
import { found, readSvg, readText, svgNames } from './testing/svg-files';

describe('the logo', () => {
  it('is the delivered set', () => {
    expect(svgNames('logo')).toEqual(['app-icon.svg', 'favicon.svg', 'mark-dark.svg', 'mark-light.svg', 'mark-mono.svg']);
  });

  it.each([
    ['mark-light.svg', '#2f6fe4', '#1b1f24'],
    ['mark-dark.svg', '#6ea0ff', '#e6e9ee'],
    ['mark-mono.svg', 'currentColor', undefined],
  ])('%s is the folder and the two arrows', (name, folder, arrows) => {
    const file = readSvg('logo', name);
    expect(file.root['stroke']).toBe(folder);
    expect(file.elements.map((element) => element.attributes['d'])).toEqual([LOGO_FOLDER, LOGO_ARROWS]);
    expect(file.elements[1].attributes['stroke']).toBe(arrows);
  });

  it('draws the folder in the accent and the arrows in the ink, which a theme sets', () => {
    const { container } = render(<LogoMark size={44} />);
    const [folder, arrows] = [...container.querySelectorAll('path')];
    expect(folder.getAttribute('d')).toBe(LOGO_FOLDER);
    expect(folder.style.stroke).toBe('var(--icon-accent, #2f6fe4)');
    expect(arrows.getAttribute('d')).toBe(LOGO_ARROWS);
    expect(arrows.style.stroke).toBe('var(--icon-ink, currentColor)');
    expect(found(container.querySelector('svg')).getAttribute('aria-hidden')).toBe('true');
  });

  it('drops the arrowheads and thickens at favicon size', () => {
    const { container } = render(<LogoMark size={16} tone="mono" title="mysync" />);
    const svg = found(container.querySelector('svg'));
    expect(svg.getAttribute('stroke-width')).toBe('2.75');
    expect(svg.getAttribute('aria-label')).toBe('mysync');
    expect(container.querySelectorAll('path')[1].getAttribute('d')).toBe(LOGO_ARROWS_SMALL);
    expect(container.querySelectorAll('path')[1].getAttribute('style')).toBeNull();
  });

  it.each([
    [16, 2.75],
    [32, 2.25],
    [48, 2],
    [132, 1.5],
  ])('at %i px draws a %d px stroke, as the sheet does', (size, stroke) => {
    expect(logoStrokeWidth(size)).toBe(stroke);
  });

  it('has the favicon file exactly, as a data URL', () => {
    expect(FAVICON_SVG).toBe(readText('logo', 'favicon.svg').trim());
    expect(decodeURIComponent(FAVICON_DATA_URL.replace('data:image/svg+xml,', ''))).toBe(FAVICON_SVG);
    expect(FAVICON_DATA_URL).not.toMatch(/["'<> ]/);
  });

  it('has the app tile of app-icon.svg', () => {
    const file = readSvg('logo', 'app-icon.svg');
    const { container } = render(<AppIcon size={512} />);
    const svg = found(container.querySelector('svg'));
    expect(svg.getAttribute('viewBox')).toBe(file.root['viewBox']);
    expect([...svg.children].map((child) => child.getAttribute('d') ?? child.tagName)).toEqual(
      file.elements.map((element) => element.attributes['d'] ?? element.tag),
    );
  });
});
