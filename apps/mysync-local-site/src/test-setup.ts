import { cleanup } from '@testing-library/react';
import { afterEach, vi } from 'vitest';
import { FakeEventSource } from './testing/server';

// jsdom doesn't implement scrolling; the virtualized list asks for it.
window.scrollTo = vi.fn() as unknown as typeof window.scrollTo;
vi.stubGlobal('EventSource', FakeEventSource);

afterEach(() => {
  cleanup();
  FakeEventSource.reset();
  vi.unstubAllGlobals();
  vi.stubGlobal('EventSource', FakeEventSource);
  window.location.hash = '';
  window.localStorage.clear();
  document.documentElement.removeAttribute('data-theme');
});
