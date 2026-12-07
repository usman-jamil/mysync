// The page's model of `mysync web`: the snapshot the event stream starts with, then every event
// applied by a pure reducer (tested on its own). After a job ends, and when notes or publications
// change, the page reads /api/state again for the activity list.

import type { DirectionDto, ErrorDto, JobEventDto, OutcomeDto, RunningDto, StateDto } from './types';

export interface SiteState {
  state: StateDto | null;
  /** The event stream is open. */
  connected: boolean;
  /** Bumped by `notes-changed` / `publications-changed`, so an open screen reloads its list. */
  notesVersion: number;
  publicationsVersion: number;
  /** The last job that ended in this page's lifetime (for banners and the mass-delete question). */
  ended: { event: JobEventDto; seq: number } | null;
}

export type SiteEvent =
  | { type: 'snapshot'; data: StateDto }
  | { type: 'state'; data: StateDto }
  | { type: 'job'; data: JobEventDto }
  | { type: 'phase'; data: { phase: string } }
  | { type: 'planned'; data: { direction: 'upload' | 'download'; files: number; bytes: number } }
  | { type: 'progress'; data: { direction: 'upload' | 'download'; bytesDone: number; bytesPerSecond: number } }
  | { type: 'file-started'; data: { direction: 'upload' | 'download'; path: string } }
  | { type: 'file-finished'; data: { direction: 'upload' | 'download'; path: string } }
  | { type: 'notes-changed' }
  | { type: 'publications-changed' }
  | { type: 'connected' }
  | { type: 'disconnected' };

export const initialSite: SiteState = { state: null, connected: false, notesVersion: 0, publicationsVersion: 0, ended: null };

function withRunning(site: SiteState, change: (running: RunningDto) => RunningDto): SiteState {
  const state = site.state;
  if (!state?.running) return site;
  return { ...site, state: { ...state, running: change(state.running) } };
}

function direction(running: RunningDto, which: 'upload' | 'download', change: (d: DirectionDto) => DirectionDto): RunningDto {
  const current = running[which] ?? { files: 0, bytes: 0, filesDone: 0, bytesDone: 0, rate: 0, current: null };
  return { ...running, [which]: change(current) };
}

export function reduce(site: SiteState, event: SiteEvent): SiteState {
  switch (event.type) {
    case 'snapshot':
      return { ...site, state: event.data, connected: true };
    case 'state': {
      // A fresh read: keep the per-file list the events built if the same job is still running.
      const mine = site.state?.running;
      const fresh = event.data.running;
      if (mine && fresh && mine.job.kind === fresh.job.kind) {
        return { ...site, state: { ...event.data, running: { ...fresh, ...pickProgress(mine, fresh) } } };
      }
      return { ...site, state: event.data };
    }
    case 'connected':
      return { ...site, connected: true };
    case 'disconnected':
      return { ...site, connected: false };
    case 'notes-changed':
      return { ...site, notesVersion: site.notesVersion + 1 };
    case 'publications-changed':
      return { ...site, publicationsVersion: site.publicationsVersion + 1 };
    case 'phase':
      return withRunning(site, (running) => ({ ...running, phase: event.data.phase }));
    case 'planned':
      return withRunning(site, (running) => direction(running, event.data.direction, () => ({ files: event.data.files, bytes: event.data.bytes, filesDone: 0, bytesDone: 0, rate: 0, current: null })));
    case 'progress':
      return withRunning(site, (running) => direction(running, event.data.direction, (d) => ({ ...d, bytesDone: event.data.bytesDone, rate: event.data.bytesPerSecond })));
    case 'file-started':
      return withRunning(site, (running) => direction(running, event.data.direction, (d) => ({ ...d, current: event.data.path })));
    case 'file-finished':
      return withRunning(site, (running) => ({
        ...direction(running, event.data.direction, (d) => ({ ...d, filesDone: d.filesDone + 1 })),
        finished: [...running.finished, event.data.path],
      }));
    case 'job':
      return job(site, event.data);
  }
}

function pickProgress(mine: RunningDto, theirs: RunningDto): Partial<RunningDto> {
  // The server's copy is as new as ours or newer, except the per-file list, which it also keeps.
  return mine.finished.length > theirs.finished.length ? { finished: mine.finished } : {};
}

function job(site: SiteState, event: JobEventDto): SiteState {
  const state = site.state;
  if (!state) return site;
  if (event.event === 'started') {
    return { ...site, state: { ...state, running: { job: event.job, phase: null, upload: null, download: null, finished: [], cancelling: false } } };
  }

  const last: OutcomeDto = { job: event.job, outcome: event.event, result: event.result, error: event.error, time: new Date().toISOString() };
  let problem: ErrorDto | null = state.problem;
  if (event.job.kind === 'rescan' && event.event === 'failed') problem = event.error;
  if (event.job.kind === 'rescan' && event.event === 'finished') problem = null;
  const status = event.result?.status ?? state.status;
  return {
    ...site,
    state: { ...state, running: null, last, problem, status },
    ended: { event, seq: (site.ended?.seq ?? 0) + 1 },
  };
}

/** A running job's request to stop has been sent. */
export function cancelling(site: SiteState): SiteState {
  return withRunning(site, (running) => ({ ...running, cancelling: true }));
}
