import { useEffect, useRef, useState } from 'react';
import type { KeyAction } from '../lib/keys';
import { folderFromHash } from '../lib/paths';

/** The folder in the location hash, kept in step with Back, Forward and edited links. */
export function useHashFolder(): string {
  const [folder, setFolder] = useState(() => folderFromHash(window.location.hash));
  useEffect(() => {
    const update = () => setFolder(folderFromHash(window.location.hash));
    window.addEventListener('hashchange', update);
    return () => window.removeEventListener('hashchange', update);
  }, []);
  return folder;
}

export function useDebounced<T>(value: T, delayMs: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = window.setTimeout(() => setDebounced(value), delayMs);
    return () => window.clearTimeout(timer);
  }, [value, delayMs]);
  return debounced;
}

/** A screen's key handlers; a handler that returns `false` lets the page's own handling go on. */
export type KeyHandlers = Partial<Record<KeyAction, () => boolean | void>>;

/** Where the open screen puts its handlers for the page's keyboard listener. */
export interface KeyRegistry {
  current: KeyHandlers;
}

/** Registers a screen's handlers while it is shown (the latest closures, every render). */
export function useScreenKeys(registry: KeyRegistry, handlers: KeyHandlers) {
  const latest = useRef(handlers);
  latest.current = handlers;
  useEffect(() => {
    const proxy: KeyHandlers = {};
    for (const action of Object.keys(latest.current) as KeyAction[]) proxy[action] = () => latest.current[action]?.();
    registry.current = proxy;
    return () => {
      if (registry.current === proxy) registry.current = {};
    };
  }, [registry, Object.keys(handlers).sort().join(',')]); // eslint-disable-line react-hooks/exhaustive-deps
}
