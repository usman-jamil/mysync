// Reads the delivered SVG files for the tests: the elements of each, as plain data.

import { readdirSync, readFileSync } from 'node:fs';
import { join } from 'node:path';

export const ASSETS = join(import.meta.dirname, '..', '..', 'assets');

export interface SvgFile {
  root: Record<string, string>;
  elements: { tag: string; attributes: Record<string, string> }[];
}

export function readSvg(folder: 'icons' | 'logo', name: string): SvgFile {
  const document = new DOMParser().parseFromString(readFileSync(join(ASSETS, folder, name), 'utf8'), 'image/svg+xml');
  const svg = document.documentElement;
  return {
    root: attributes(svg),
    elements: [...svg.children].map((child) => ({ tag: child.tagName, attributes: attributes(child) })),
  };
}

export function svgNames(folder: 'icons' | 'logo'): string[] {
  return readdirSync(join(ASSETS, folder)).filter((name) => name.endsWith('.svg')).sort();
}

export function readText(folder: 'icons' | 'logo', name: string): string {
  return readFileSync(join(ASSETS, folder, name), 'utf8');
}

function attributes(element: Element): Record<string, string> {
  return Object.fromEntries([...element.attributes].map((attribute) => [attribute.name, attribute.value]));
}

/** The one element a query must find. */
export function found<T extends Element>(element: T | null | undefined, what = 'element'): T {
  if (!element) throw new Error(`No ${what} found`);
  return element;
}
