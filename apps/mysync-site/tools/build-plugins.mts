// Build-time plugins for mysync-site: the shared ones (tools/site-build) with this page's contract.
// The CLI embeds the build output and depends on its exact shape (README.md, "Build output contract").

import type { Plugin } from 'vite';
import * as shared from '../../../tools/site-build/build-plugins.mts';

/** Exactly these files, nothing else: the CLI's static index.html and embedding rely on it. */
export const BUILD_OUTPUT = ['assets/THIRD-PARTY-NOTICES.txt', 'assets/app.css', 'assets/app.js', 'index.html'] as const;

export const CONTENT_SECURITY_POLICY = [
  "default-src 'none'",
  "script-src 'self'",
  "style-src 'self'",
  "img-src 'self' data:",
  "connect-src 'none'",
  "font-src 'none'",
  "base-uri 'none'",
  "form-action 'none'",
].join('; ');

const CONTRACT: shared.OutputContract = {
  app: 'mysync-site',
  files: BUILD_OUTPUT,
  requiredHtml: [
    '<script src="./site-data.js"></script>',
    'src="./assets/app.js"',
    'href="./assets/app.css"',
    `<meta http-equiv="Content-Security-Policy" content="${CONTENT_SECURITY_POLICY}" />`,
    '<meta name="referrer" content="no-referrer" />',
  ],
};

/** The static website can't send response headers, so the policy is a meta tag (build only). */
export const contentSecurityPolicy = (): Plugin => shared.contentSecurityPolicy('mysync-site', CONTENT_SECURITY_POLICY);

/** assets/THIRD-PARTY-NOTICES.txt: every publication redistributes app.js, so its licenses go with it. */
export const thirdPartyNotices = (): Plugin => shared.thirdPartyNotices('mysync-site');

/** Fails the build if the output isn't exactly BUILD_OUTPUT, or index.html breaks the contract. */
export const buildOutputContract = (outDir: string): Plugin => shared.buildOutputContract(outDir, CONTRACT);

/** Every way the folder differs from the contract; empty when it matches. */
export const checkBuildOutput = (outDir: string): string[] => shared.checkOutput(outDir, CONTRACT);
