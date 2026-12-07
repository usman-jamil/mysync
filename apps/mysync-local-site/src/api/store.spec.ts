import { entry, stateOf, statusOf } from '../testing/server';
import { cancelling, initialSite, reduce, type SiteState } from './store';
import type { JobDto } from './types';

const sync: JobDto = { kind: 'sync', name: 'sync', pushPath: null, pushShare: null, publishId: null };
const rescan: JobDto = { kind: 'rescan', name: 'rescan', pushPath: null, pushShare: null, publishId: null };

function loaded(): SiteState {
  return reduce(initialSite, { type: 'snapshot', data: stateOf(statusOf([entry('a.txt', 'new-here')])) });
}

describe('the page’s model of mysync web', () => {
  it('starts from the snapshot', () => {
    const site = loaded();
    expect(site.connected).toBe(true);
    expect(site.state?.status?.entries).toHaveLength(1);
  });

  it('follows a job from start to finish', () => {
    let site = reduce(loaded(), { type: 'job', data: { event: 'started', job: sync, result: null, error: null } });
    expect(site.state?.running?.job.kind).toBe('sync');
    site = reduce(site, { type: 'phase', data: { phase: 'uploading' } });
    site = reduce(site, { type: 'planned', data: { direction: 'upload', files: 2, bytes: 200 } });
    site = reduce(site, { type: 'file-started', data: { direction: 'upload', path: 'a.txt' } });
    site = reduce(site, { type: 'progress', data: { direction: 'upload', bytesDone: 100, bytesPerSecond: 50 } });
    site = reduce(site, { type: 'file-finished', data: { direction: 'upload', path: 'a.txt' } });
    expect(site.state?.running).toMatchObject({ phase: 'uploading', upload: { files: 2, bytes: 200, filesDone: 1, bytesDone: 100, rate: 50, current: 'a.txt' }, finished: ['a.txt'] });

    const status = statusOf([entry('a.txt', 'synced')]);
    site = reduce(site, { type: 'job', data: { event: 'finished', job: sync, result: { status, sync: null, push: null, publish: null, unpublish: null }, error: null } });
    expect(site.state?.running).toBeNull();
    expect(site.state?.status).toBe(status);
    expect(site.ended?.seq).toBe(1);
    expect(site.state?.last?.outcome).toBe('finished');
  });

  it('ignores progress when nothing runs', () => {
    const site = loaded();
    expect(reduce(site, { type: 'progress', data: { direction: 'upload', bytesDone: 1, bytesPerSecond: 1 } })).toBe(site);
  });

  it('records a failed rescan as the problem, and a working one clears it', () => {
    const error = { code: 'Storage.Unreachable', description: 'unreachable', type: 'failure' as const };
    let site = reduce(loaded(), { type: 'job', data: { event: 'started', job: rescan, result: null, error: null } });
    site = reduce(site, { type: 'job', data: { event: 'failed', job: rescan, result: null, error } });
    expect(site.state?.problem).toEqual(error);
    site = reduce(site, { type: 'job', data: { event: 'finished', job: rescan, result: { status: statusOf([]), sync: null, push: null, publish: null, unpublish: null }, error: null } });
    expect(site.state?.problem).toBeNull();
  });

  it('keeps its per-file list when a fresher state arrives mid-job', () => {
    let site = reduce(loaded(), { type: 'job', data: { event: 'started', job: sync, result: null, error: null } });
    site = reduce(site, { type: 'file-finished', data: { direction: 'download', path: 'b.txt' } });
    const fresh = stateOf(statusOf([]), { running: { job: sync, phase: 'downloading', upload: null, download: null, finished: [], cancelling: false } });
    site = reduce(site, { type: 'state', data: fresh });
    expect(site.state?.running?.phase).toBe('downloading');
    expect(site.state?.running?.finished).toEqual(['b.txt']);
  });

  it('counts note and publication changes, and the connection', () => {
    let site = reduce(loaded(), { type: 'notes-changed' });
    site = reduce(site, { type: 'publications-changed' });
    site = reduce(site, { type: 'disconnected' });
    expect(site).toMatchObject({ notesVersion: 1, publicationsVersion: 1, connected: false });
  });

  it('marks a job as cancelling', () => {
    const site = reduce(loaded(), { type: 'job', data: { event: 'started', job: sync, result: null, error: null } });
    expect(cancelling(site).state?.running?.cancelling).toBe(true);
  });
});
