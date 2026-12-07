// A stand-in for `mysync web` in the page's tests: fetch answered by route, and an EventSource the
// test drives (`FakeEventSource.emit`). Every request is recorded, so a test can say "this was never
// asked for" as well as "this was sent".

import { act } from '@testing-library/react';
import { vi } from 'vitest';
import type { EntryDto, FileStatus, StateDto, StatusDto } from '../api/types';

type Listener = (event: MessageEvent<string>) => void;

export class FakeEventSource {
  static instances: FakeEventSource[] = [];

  readonly url: string;
  onopen: (() => void) | null = null;
  onerror: (() => void) | null = null;
  closed = false;
  private readonly listeners = new Map<string, Set<Listener>>();

  constructor(url: string) {
    this.url = url;
    FakeEventSource.instances.push(this);
  }

  addEventListener(type: string, listener: Listener) {
    let set = this.listeners.get(type);
    if (!set) {
      set = new Set();
      this.listeners.set(type, set);
    }
    set.add(listener);
  }

  removeEventListener(type: string, listener: Listener) {
    this.listeners.get(type)?.delete(listener);
  }

  close() {
    this.closed = true;
  }

  dispatch(type: string, data?: unknown) {
    const message = new MessageEvent<string>(type, { data: data === undefined ? '' : JSON.stringify(data) });
    for (const listener of this.listeners.get(type) ?? []) listener(message);
  }

  static get current(): FakeEventSource {
    const open = FakeEventSource.instances.filter((source) => !source.closed);
    const last = open[open.length - 1];
    if (!last) throw new Error('The page has no open event stream.');
    return last;
  }

  /** Sends one server-sent event to the page, inside act(). */
  static emit(type: string, data?: unknown) {
    act(() => FakeEventSource.current.dispatch(type, data));
  }

  static reset() {
    FakeEventSource.instances = [];
  }
}

export interface Request {
  method: string;
  path: string;
  body: unknown;
  headers: Record<string, string>;
}

type Handler = (request: Request) => { status?: number; body?: unknown } | undefined;

/** Routes keyed `METHOD /path` (query left out); a handler returning undefined means 404. */
export class FakeServer {
  readonly requests: Request[] = [];
  private readonly routes = new Map<string, Handler>();

  constructor(public state: StateDto) {
    this.on('GET /api/state', () => ({ body: this.state }));
    for (const route of ['rescan', 'sync', 'resolve', 'push', 'publish', 'unpublish', 'cancel', 'quit']) this.on(`POST /api/${route}`, () => ({ status: 202, body: { accepted: true } }));
  }

  on(route: string, handler: Handler): this {
    this.routes.set(route, handler);
    return this;
  }

  /** Requests to a route (`POST /api/sync`), in order. */
  sent(route: string): Request[] {
    return this.requests.filter((request) => `${request.method} ${request.path.split('?')[0]}` === route);
  }

  install() {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: string, init?: RequestInit) => {
        const method = init?.method ?? 'GET';
        const headers = Object.fromEntries(Object.entries((init?.headers as Record<string, string> | undefined) ?? {}));
        const request: Request = { method, path: input, body: init?.body ? JSON.parse(init.body as string) : undefined, headers };
        this.requests.push(request);
        const handler = this.routes.get(`${method} ${input.split('?')[0]}`);
        const answer = handler?.(request);
        if (!answer) return new Response(JSON.stringify({ error: { code: 'Web.NotFound', description: 'Not found.', type: 'not-found' } }), { status: 404 });
        return new Response(answer.body === undefined ? '' : JSON.stringify(answer.body), { status: answer.status ?? 200 });
      }),
    );
    return this;
  }
}

let counter = 0;

export function entry(path: string, status: FileStatus, extra: Partial<EntryDto> = {}): EntryDto {
  const inShare = !['new-here', 'ignored', 'skipped'].includes(status) && status !== 'deleted-in-share';
  const onDisk = !['new-in-share', 'deleted-here'].includes(status);
  return {
    path,
    isFolder: false,
    status,
    size: 1024 + counter++,
    mtimeUtc: '2026-12-01T10:00:00Z',
    changedBy: status.endsWith('in-share') ? 'ali@SERVER01' : null,
    changedAt: status.endsWith('in-share') ? 43 : null,
    conflictKind: status === 'conflict' ? 'modify/modify' : null,
    detail: status === 'skipped' ? 'locked' : null,
    recorded: status === 'conflict',
    inShare: status === 'deleted-here' ? true : inShare,
    onDisk,
    ...extra,
  };
}

export function statusOf(entries: EntryDto[], extra: Partial<StatusDto> = {}): StatusDto {
  const files = entries.filter((e) => !e.isFolder);
  const count = (statuses: FileStatus[]) => files.filter((e) => statuses.includes(e.status));
  const up = count(['new-here', 'changed-here']);
  const down = count(['new-in-share', 'changed-in-share']);
  const toDelete = count(['deleted-here', 'deleted-in-share']).length;
  return {
    shareId: '0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10',
    names: ['next-wave'],
    storage: { provider: 'azure-blob', account: 'teamstore', container: 'mysync' },
    rootPath: '/home/usman/next-wave',
    headRevision: 42,
    headUpdatedBy: 'ali@SERVER01',
    headUpdatedUtc: '2026-12-01T10:00:00Z',
    compression: 'gzip',
    shareEntryCount: 10,
    toUpload: { files: up.length, bytes: up.reduce((n, e) => n + (e.size ?? 0), 0) },
    toDownload: { files: down.length, bytes: down.reduce((n, e) => n + (e.size ?? 0), 0) },
    toDelete,
    conflicts: count(['conflict']).length,
    skipped: count(['skipped']).length,
    pendingChanges: up.length + down.length + toDelete,
    noteCount: 2,
    newestNoteUtc: '2026-12-01T09:00:00Z',
    warnings: [],
    conflictDetails: count(['conflict']).map((e) => ({
      path: e.path,
      kind: 'modify/modify',
      local: { type: 'file', size: 2048, mtimeUtc: '2026-12-01T08:00:00Z' },
      remote: { type: 'file', size: 4096, mtimeUtc: '2026-12-01T07:00:00Z' },
      remoteRevision: 41,
      remoteUpdatedBy: 'ali@SERVER01',
    })),
    entries,
    ...extra,
  };
}

export function stateOf(status: StatusDto | null, extra: Partial<StateDto> = {}): StateDto {
  return {
    share: { shareId: status?.shareId ?? '0b6f3c1e-8f0a-4c43-9d3e-5a1f2b7c9e10', shareName: 'next-wave', folderPath: '/home/usman/next-wave', mysyncVersion: '0.21.0' },
    status,
    problem: null,
    running: null,
    last: null,
    activity: [],
    ...extra,
  };
}

/** One file of every status, plus a folder with a few inside. */
export function everyStatus(): EntryDto[] {
  return [
    entry('changed-here.txt', 'changed-here'),
    entry('changed-in-share.txt', 'changed-in-share'),
    entry('conflict.txt', 'conflict'),
    entry('deleted-here.txt', 'deleted-here'),
    entry('deleted-in-share.txt', 'deleted-in-share'),
    { ...entry('docs', 'synced'), isFolder: true, size: null },
    entry('docs/guide.md', 'synced'),
    entry('docs/new.md', 'new-here'),
    entry('ignored.log', 'ignored'),
    entry('new-here.txt', 'new-here'),
    entry('new-in-share.txt', 'new-in-share'),
    entry('skipped.txt', 'skipped'),
    entry('synced.txt', 'synced'),
  ];
}
