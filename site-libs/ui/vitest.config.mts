/// <reference types='vitest' />
import { nxViteTsPaths } from '@nx/vite/plugins/nx-tsconfig-paths.plugin';
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Tests only: the library has no build of its own; the apps that use it bundle its source.
export default defineConfig(() => ({
  root: import.meta.dirname,
  cacheDir: '../../node_modules/.vite/site-libs/ui',
  // nxViteTsPaths: @mysync/site-icons from tsconfig.base.json's paths.
  plugins: [react(), nxViteTsPaths()],
  test: {
    name: 'site-ui',
    watch: false,
    globals: true,
    environment: 'jsdom',
    setupFiles: ['./src/test-setup.ts'],
    include: ['src/**/*.{test,spec}.{ts,tsx}'],
    reporters: ['default'],
    coverage: {
      reportsDirectory: '../../coverage/site-libs/ui',
      provider: 'v8' as const,
    },
  },
}));
