// Build-time plugins for mysync-local-site: the shared ones (tools/site-build) with this page's
// contract. The CLI embeds the build (libs/mysync/local-site-assets) and serves exactly these files.

import type { Plugin } from 'vite';
import * as shared from '../../../tools/site-build/build-plugins.mts';

/** Exactly these files, nothing else: the local server serves index.html and assets/<name>. */
export const BUILD_OUTPUT = ['assets/THIRD-PARTY-NOTICES.txt', 'assets/app.css', 'assets/app.js', 'index.html'] as const;

/**
 * The publication page's policy, with the page's own API (`connect-src 'self'`: fetch and the
 * event stream) and no framing. Must equal the header `mysync web` sends (SecurityMiddleware), which
 * a test of libs/mysync/local-site-assets checks; `frame-ancestors` only works as that header.
 */
export const CONTENT_SECURITY_POLICY = [
  "default-src 'none'",
  "script-src 'self'",
  "style-src 'self'",
  "img-src 'self' data:",
  "connect-src 'self'",
  "font-src 'none'",
  "base-uri 'none'",
  "form-action 'none'",
  "frame-ancestors 'none'",
].join('; ');

const CONTRACT: shared.OutputContract = {
  app: 'mysync-local-site',
  files: BUILD_OUTPUT,
  requiredHtml: [
    'src="./assets/app.js"',
    'href="./assets/app.css"',
    `<meta http-equiv="Content-Security-Policy" content="${CONTENT_SECURITY_POLICY}" />`,
    '<meta name="referrer" content="no-referrer" />',
  ],
};

export const contentSecurityPolicy = (): Plugin => shared.contentSecurityPolicy('mysync-local-site', CONTENT_SECURITY_POLICY);

/** assets/THIRD-PARTY-NOTICES.txt: the mysync binary redistributes app.js, so its licenses go with it. */
export const thirdPartyNotices = (): Plugin => shared.thirdPartyNotices('mysync-local-site');

export const buildOutputContract = (outDir: string): Plugin => shared.buildOutputContract(outDir, CONTRACT);

/** Every way the folder differs from the contract; empty when it matches. */
export const checkBuildOutput = (outDir: string): string[] => shared.checkOutput(outDir, CONTRACT);
