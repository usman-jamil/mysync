import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { BUILD_OUTPUT, checkBuildOutput, CONTENT_SECURITY_POLICY } from './build-plugins.mts';

const goodHtml = `<!doctype html><html><head>
<meta charset="utf-8" />
<meta http-equiv="Content-Security-Policy" content="${CONTENT_SECURITY_POLICY}" />
<meta name="referrer" content="no-referrer" />
<script type="module" crossorigin src="./assets/app.js"></script>
<link rel="stylesheet" crossorigin href="./assets/app.css">
</head><body><div id="root"></div></body></html>`;

describe('the local page’s build output', () => {
  let folder: string;

  beforeEach(() => {
    folder = mkdtempSync(join(tmpdir(), 'mysync-local-site-'));
    write('index.html', goodHtml);
    write('assets/app.js', 'console.log(1)');
    write('assets/app.css', 'body{}');
    write('assets/THIRD-PARTY-NOTICES.txt', 'react');
  });

  afterEach(() => rmSync(folder, { recursive: true, force: true }));

  function write(name: string, text: string) {
    mkdirSync(dirname(join(folder, name)), { recursive: true });
    writeFileSync(join(folder, name), text);
  }

  it('accepts exactly the four files', () => {
    expect(BUILD_OUTPUT).toHaveLength(4);
    expect(checkBuildOutput(folder)).toEqual([]);
  });

  it.each([
    ['an extra chunk', () => write('assets/chunk-1.js', 'x'), 'unexpected file assets/chunk-1.js'],
    ['site-data.js', () => write('site-data.js', 'x'), 'unexpected file site-data.js'],
    ['a missing notices file', () => rmSync(join(folder, 'assets/THIRD-PARTY-NOTICES.txt')), 'missing assets/THIRD-PARTY-NOTICES.txt'],
    ['an inline script', () => write('index.html', goodHtml.replace('</body>', '<script>alert(1)</script></body>')), 'inline script'],
    ['no CSP', () => write('index.html', goodHtml.replace(/<meta http-equiv[^>]*>/, '')), 'Content-Security-Policy'],
  ])('rejects %s', (_name, change, problem) => {
    change();
    expect(checkBuildOutput(folder).join('\n')).toContain(problem);
  });

  it('allows the page’s own API and no framing', () => {
    expect(CONTENT_SECURITY_POLICY).toContain("connect-src 'self'");
    expect(CONTENT_SECURITY_POLICY).toContain("frame-ancestors 'none'");
  });

  it('has the policy mysync web sends as a header', () => {
    const cs = readFileSync(resolve(__dirname, '../../../libs/mysync/local-site-host/Hosting/SecurityMiddleware.cs'), 'utf8');
    const header = /ContentSecurityPolicy\s*=\s*"([^"]+)"/.exec(cs)?.[1];
    expect(header).toBe(CONTENT_SECURITY_POLICY);
  });
});
