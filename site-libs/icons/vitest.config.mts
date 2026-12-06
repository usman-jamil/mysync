/// <reference types='vitest' />
import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Tests only: the library has no build of its own; the apps that use it bundle its source.
export default defineConfig(() => ({
  root: import.meta.dirname,
  cacheDir: '../../node_modules/.vite/site-libs/icons',
  plugins: [react()],
  test: {
    name: 'site-icons',
    watch: false,
    globals: true,
    environment: 'jsdom',
    include: ['src/**/*.{test,spec}.{ts,tsx}'],
    reporters: ['default'],
    coverage: {
      reportsDirectory: '../../coverage/site-libs/icons',
      provider: 'v8' as const,
    },
  },
}));
