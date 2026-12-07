import type { DiffDto, ErrorDto, NoteAddedDto, NoteListDto, PublicationListDto, StateDto } from './types';

/** What a call to `mysync web` came back with: the value, or the server's error (or a network one). */
export type ApiResult<T> = { ok: true; value: T } | { ok: false; error: ErrorDto };

const offline: ErrorDto = { code: 'Web.Offline', description: 'mysync web isn’t answering. Start it again in the folder’s terminal.', type: 'failure' };

async function call<T>(method: 'GET' | 'POST', path: string, body?: unknown): Promise<ApiResult<T>> {
  let response: Response;
  try {
    response = await fetch(path, {
      method,
      credentials: 'same-origin',
      cache: 'no-store',
      // The server refuses a POST without this header (and the page's Origin): another site can't send it.
      headers: method === 'POST' ? { 'Content-Type': 'application/json', 'X-MySync': '1' } : undefined,
      body: method === 'POST' ? JSON.stringify(body ?? {}) : undefined,
    });
  } catch {
    return { ok: false, error: offline };
  }

  const text = await response.text();
  const json: unknown = text === '' ? null : safeParse(text);
  if (response.ok) return { ok: true, value: json as T };
  const error = (json as { error?: ErrorDto } | null)?.error;
  return {
    ok: false,
    error: error ?? { code: `Web.Http${response.status}`, description: `mysync web answered ${response.status}.`, type: 'failure' },
  };
}

function safeParse(text: string): unknown {
  try {
    return JSON.parse(text);
  } catch {
    return null;
  }
}

/** The routes of `mysync web` (LocalSiteRoutes.Table), one function each. */
export const api = {
  state: () => call<StateDto>('GET', '/api/state'),
  rescan: () => call<{ accepted: boolean }>('POST', '/api/rescan'),
  sync: (allowMassDelete = false) => call<{ accepted: boolean }>('POST', '/api/sync', { allowMassDelete, noDelete: false }),
  resolve: (keep: 'local' | 'remote', paths: string[] | 'all') =>
    call<{ accepted: boolean }>('POST', '/api/resolve', paths === 'all' ? { all: true, keep } : { paths, all: false, keep }),
  diff: (path: string) => call<DiffDto>('GET', `/api/diff?path=${encodeURIComponent(path)}`),
  push: (path: string, share: string, create: boolean) => call<{ accepted: boolean }>('POST', '/api/push', { path, share, create }),
  publications: () => call<PublicationListDto>('GET', '/api/publications'),
  publish: (title: string) => call<{ accepted: boolean }>('POST', '/api/publish', { title }),
  unpublish: (publishId: string) => call<{ accepted: boolean }>('POST', '/api/unpublish', { publishId }),
  notes: () => call<NoteListDto>('GET', '/api/notes'),
  addNote: (text: string) => call<NoteAddedDto>('POST', '/api/notes', { text }),
  deleteNote: (id: string) => call<{ id: string; shortId: string }>('POST', '/api/notes/delete', { id }),
  cancel: () => call<{ accepted: boolean }>('POST', '/api/cancel'),
  quit: () => call<{ accepted: boolean }>('POST', '/api/quit'),
};

/** The share's version of a file: a plain link, so the browser downloads it itself. */
export function downloadUrl(path: string): string {
  return `/api/download?path=${encodeURIComponent(path)}`;
}

export type Api = typeof api;
