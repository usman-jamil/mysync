/// <reference types='vitest' />
import { resolve } from 'node:path';
import { nxViteTsPaths } from '@nx/vite/plugins/nx-tsconfig-paths.plugin';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vite';
import { buildOutputContract, contentSecurityPolicy, thirdPartyNotices } from './tools/build-plugins.mts';

const outDir = resolve(import.meta.dirname, '../../dist/apps/mysync-local-site');

// The build output is embedded in the mysync binary and served by `mysync web`, which depends on its
// exact shape: index.html, assets/app.js, assets/app.css, assets/THIRD-PARTY-NOTICES.txt (README.md).
export default defineConfig(() => ({
  root: import.meta.dirname,
  cacheDir: '../../node_modules/.vite/apps/mysync-local-site',
  base: './',
  server: { port: 4210, host: 'localhost' },
  preview: { port: 4210, host: 'localhost' },
  plugins: [react(), nxViteTsPaths(), contentSecurityPolicy(), thirdPartyNotices(), buildOutputContract(outDir)],
  build: {
    outDir,
    emptyOutDir: true,
    copyPublicDir: false,
    sourcemap: false,
    modulePreload: false,
    cssCodeSplit: false,
    // Nothing is emitted as a separate image or font: icons are inline SVG components.
    assetsInlineLimit: Number.MAX_SAFE_INTEGER,
    reportCompressedSize: false,
    rolldownOptions: {
      output: {
        // Fixed names: the server knows them, and the binary holds exactly one copy.
        entryFileNames: 'assets/app.js',
        chunkFileNames: 'assets/app.js',
        assetFileNames: (asset: { names?: string[] }) =>
          (asset.names ?? []).some((name) => name.endsWith('.css')) ? 'assets/app.css' : 'assets/[name][extname]',
        codeSplitting: false,
      },
    },
  },
  define: {
    'import.meta.vitest': undefined,
  },
  test: {
    name: 'mysync-local-site',
    watch: false,
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test-setup.ts'],
    include: ['{src,tests,tools}/**/*.{test,spec}.{ts,mts,tsx}'],
    reporters: ['default'],
    coverage: {
      reportsDirectory: '../../coverage/apps/mysync-local-site',
      provider: 'v8' as const,
    },
  },
}));
