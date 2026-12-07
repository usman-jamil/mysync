// Build-time plugins every mysync web app uses (apps/mysync-site, apps/mysync-local-site). The CLI
// embeds each app's build and depends on its exact shape; each app passes its own file list, CSP
// and required index.html lines, and these keep the output that way.

import { existsSync, readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative, sep } from 'node:path';
import type { Plugin } from 'vite';

/**
 * The policy as a meta tag (a static website can't send headers; the local host sends it as a
 * header too). Build only: the dev server's hot reload uses inline scripts the policy would block.
 */
export function contentSecurityPolicy(app: string, policy: string): Plugin {
  return {
    name: `${app}:csp`,
    apply: 'build',
    transformIndexHtml: {
      order: 'post',
      handler: (html) =>
        html.replace('<meta charset="utf-8" />', `<meta charset="utf-8" />\n    <meta http-equiv="Content-Security-Policy" content="${policy}" />`),
    },
  };
}

interface BundledPackage {
  name: string;
  version: string;
  license: string;
  text: string;
}

/**
 * assets/THIRD-PARTY-NOTICES.txt: the license of every npm package bundled into app.js, since
 * every copy of the page (a publication, the mysync binary) redistributes it. Fails the build if
 * a bundled package has no license.
 */
export function thirdPartyNotices(app: string): Plugin {
  return {
    name: `${app}:third-party-notices`,
    apply: 'build',
    generateBundle(_options, bundle) {
      const roots = new Set<string>();
      for (const output of Object.values(bundle)) {
        if (output.type !== 'chunk') continue;
        for (const id of output.moduleIds) {
          const root = packageRoot(id);
          if (root) roots.add(root);
        }
      }

      const packages = [...roots].map(readPackage).sort((a, b) => a.name.localeCompare(b.name));
      if (packages.length === 0) {
        this.error('No bundled npm packages were found; the notices would be empty.');
      }

      const body = packages
        .map((p) => `${p.name}@${p.version} (${p.license})\n${'-'.repeat(72)}\n${p.text.trim()}\n`)
        .join('\n\n');
      this.emitFile({
        type: 'asset',
        fileName: 'assets/THIRD-PARTY-NOTICES.txt',
        source: `Third-party software bundled in this page (assets/app.js)\n\n${body}`,
      });
    },
  };
}

export interface OutputContract {
  /** The app's name, for messages (`mysync-site`). */
  app: string;
  /** Exactly these files, `/`-separated, sorted. */
  files: readonly string[];
  /** Lines index.html must contain. */
  requiredHtml: readonly string[];
}

/** Fails the build if the output isn't exactly the contract's files, or index.html breaks it. */
export function buildOutputContract(outDir: string, contract: OutputContract): Plugin {
  return {
    name: `${contract.app}:build-output-contract`,
    apply: 'build',
    closeBundle() {
      const problems = checkOutput(outDir, contract);
      if (problems.length > 0) {
        throw new Error(`${contract.app} build output breaks its contract:\n  - ${problems.join('\n  - ')}`);
      }
    },
  };
}

/** Every way the folder differs from the contract; empty when it matches. */
export function checkOutput(outDir: string, contract: OutputContract): string[] {
  if (!existsSync(outDir)) return [`${outDir} does not exist`];

  const problems: string[] = [];
  const files = listFiles(outDir);
  const expected = new Set<string>(contract.files);
  for (const file of files) {
    if (!expected.has(file)) problems.push(`unexpected file ${file}`);
  }
  for (const file of contract.files) {
    if (!files.includes(file)) problems.push(`missing ${file}`);
  }

  if (files.includes('index.html')) {
    const html = readFileSync(join(outDir, 'index.html'), 'utf8');
    for (const text of contract.requiredHtml) {
      if (!html.includes(text)) problems.push(`index.html lacks ${text}`);
    }
    for (const script of html.match(/<script\b[^>]*>/g) ?? []) {
      if (!/\bsrc=/.test(script)) problems.push(`index.html has an inline script: ${script}`);
    }
    if (/<style\b/i.test(html) || /\sstyle=/i.test(html)) problems.push('index.html has inline styles');
  }

  if (files.includes('assets/app.js')) {
    const js = readFileSync(join(outDir, 'assets/app.js'), 'utf8');
    if (/sourceMappingURL/.test(js)) problems.push('assets/app.js references a source map');
    if (/\bimport\s*\(/.test(js)) problems.push('assets/app.js has a dynamic import (a second chunk)');
  }

  return problems;
}

function listFiles(folder: string): string[] {
  const found: string[] = [];
  const walk = (dir: string) => {
    for (const name of readdirSync(dir)) {
      const full = join(dir, name);
      if (statSync(full).isDirectory()) walk(full);
      else found.push(relative(folder, full).split(sep).join('/'));
    }
  };
  walk(folder);
  return found.sort();
}

function packageRoot(id: string): string | null {
  const path = id.replace(/\\/g, '/').replace(/\?.*$/, '');
  const at = path.lastIndexOf('/node_modules/');
  if (at === -1 || path.startsWith('\0')) return null;
  const rest = path.slice(at + '/node_modules/'.length).split('/');
  const name = rest[0].startsWith('@') ? `${rest[0]}/${rest[1]}` : rest[0];
  return path.slice(0, at + '/node_modules/'.length) + name;
}

function readPackage(root: string): BundledPackage {
  const manifest = JSON.parse(readFileSync(join(root, 'package.json'), 'utf8')) as {
    name: string;
    version: string;
    license?: string;
  };
  const licenseFile = readdirSync(root).find((name) => /^(licen[cs]e|copying)(\.|$)/i.test(name));
  if (!manifest.license && !licenseFile) {
    throw new Error(`${manifest.name}@${manifest.version} has no license; it can't be bundled into a mysync page.`);
  }
  return {
    name: manifest.name,
    version: manifest.version,
    license: manifest.license ?? 'see below',
    text: licenseFile ? readFileSync(join(root, licenseFile), 'utf8') : `License: ${manifest.license}`,
  };
}
