import { useCallback, useEffect, useReducer } from 'react';
import { api } from './client';
import { cancelling, initialSite, reduce, type SiteEvent, type SiteState } from './store';

const STREAM_EVENTS = ['snapshot', 'job', 'phase', 'planned', 'progress', 'file-started', 'file-finished', 'notes-changed', 'publications-changed'] as const;

/**
 * `mysync web` as React state: the event stream (`/api/events`, which starts with a snapshot) fed
 * through the reducer. EventSource reconnects by itself and gets a fresh snapshot each time.
 */
export function useSite(): [SiteState, { refresh: () => void; markCancelling: () => void }] {
  const [site, dispatch] = useReducer((state: SiteState, action: SiteEvent | { type: 'cancelling' }) => (action.type === 'cancelling' ? cancelling(state) : reduce(state, action)), initialSite);

  const refresh = useCallback(() => {
    void api.state().then((result) => {
      if (result.ok) dispatch({ type: 'state', data: result.value });
    });
  }, []);

  useEffect(() => {
    const source = new EventSource('/api/events');
    const listeners = STREAM_EVENTS.map((type) => {
      const listener = (message: MessageEvent<string>) => {
        const data: unknown = message.data ? JSON.parse(message.data) : null;
        dispatch({ type, data } as SiteEvent);
        // The activity list is the server's: read it again when something has happened.
        if ((type === 'job' && (data as { event: string }).event !== 'started') || type === 'notes-changed' || type === 'publications-changed') refresh();
      };
      source.addEventListener(type, listener as EventListener);
      return [type, listener] as const;
    });
    source.onopen = () => dispatch({ type: 'connected' });
    source.onerror = () => dispatch({ type: 'disconnected' });
    return () => {
      for (const [type, listener] of listeners) source.removeEventListener(type, listener as EventListener);
      source.close();
    };
  }, [refresh]);

  const markCancelling = useCallback(() => dispatch({ type: 'cancelling' }), []);
  return [site, { refresh, markCancelling }];
}
