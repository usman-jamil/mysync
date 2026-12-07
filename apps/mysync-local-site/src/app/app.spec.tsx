import { act, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { JobDto, JobResultDto, NoteDto, PublicationDto, PushResultDto, StateDto, StatusDto } from '../api/types';
import { entry, everyStatus, FakeEventSource, FakeServer, stateOf, statusOf } from '../testing/server';
import { App, endedNotice, massDeleteCounts } from './app';

const job = (kind: JobDto['kind'], extra: Partial<JobDto> = {}): JobDto => ({ kind, name: kind, pushPath: null, pushShare: null, publishId: null, ...extra });
const noResult: JobResultDto = { status: null, sync: null, push: null, publish: null, unpublish: null };

function start(state: StateDto = stateOf(statusOf(everyStatus()))) {
  const server = new FakeServer(state).install();
  const user = userEvent.setup();
  render(<App />);
  FakeEventSource.emit('snapshot', state);
  return { server, user };
}

const SYNC = /^Sync( \d+ changes?)?$/;

function rowOf(name: string): HTMLElement {
  const row = screen.getByText(name, { selector: '.row-name' }).closest<HTMLElement>('[role="row"]');
  if (!row) throw new Error(`no row for ${name}`);
  return row;
}

const visibleNames = () => screen.queryAllByRole('row').flatMap((row) => [...row.querySelectorAll('.row-name')].map((node) => node.textContent));

describe('the files', () => {
  it('shows every status with its icon and word, the summary, and the share in the header', () => {
    start();
    expect(screen.getByRole('heading', { level: 1, name: 'next-wave' })).toBeTruthy();
    expect(screen.getByText(/revision 42 · last changed by ali@SERVER01/)).toBeTruthy();
    for (const [name, word] of [
      ['new-here.txt', 'new here'],
      ['changed-here.txt', 'changed here'],
      ['deleted-here.txt', 'deleted here'],
      ['new-in-share.txt', 'new in share'],
      ['changed-in-share.txt', 'changed in share'],
      ['deleted-in-share.txt', 'deleted in share'],
      ['conflict.txt', 'conflict'],
      ['synced.txt', 'in sync'],
      ['ignored.log', 'ignored'],
      ['skipped.txt', 'skipped'],
    ]) {
      const badge = within(within(rowOf(name)).getAllByRole('cell')[1]).getByText(word);
      expect(badge.closest('.status-badge')?.querySelector('svg')).not.toBeNull();
    }
    expect(screen.getByRole('heading', { name: '7 changes to sync.' })).toBeTruthy();
    expect(screen.getByText(/↑ 3 files to upload/)).toBeTruthy();
    expect(screen.getByText('! 1 conflict')).toBeTruthy();
    expect(screen.getByText(/storage teamstore\/mysync · gzip/)).toBeTruthy();
  });

  it('says so when the share is new and empty, or everything is in sync', () => {
    start(stateOf(statusOf([entry('a.txt', 'synced')])));
    expect(screen.getByRole('heading', { name: 'Everything is in sync.' })).toBeTruthy();
    expect((screen.getByRole('button', { name: /^Sync$/ }) as HTMLButtonElement).disabled).toBe(false);
  });

  it('filters by the six filters with their counts', async () => {
    const { user } = start();
    const chips = within(screen.getByRole('group', { name: 'Show' }));
    expect(chips.getAllByRole('button').map((chip) => chip.textContent)).toEqual(['All13', 'Here4', 'Share3', 'Conflicts1', 'Other2', 'Synced3']);
    await user.click(chips.getByRole('button', { name: /Share/ }));
    expect(visibleNames()).toEqual(['changed-in-share.txt', 'deleted-in-share.txt', 'new-in-share.txt']);
    await user.click(chips.getByRole('button', { name: /Other/ }));
    expect(visibleNames()).toEqual(['ignored.log', 'skipped.txt']);
    expect((chips.getByRole('button', { name: /Other/ })).getAttribute('aria-pressed')).toBe('true');
  });

  it('searches the whole folder, and opens folders through the breadcrumbs', async () => {
    const { user } = start();
    expect((screen.getByRole('link', { name: 'docs' })).getAttribute('href')).toBe('#/docs');
    act(() => {
      window.location.hash = '#/docs';
      window.dispatchEvent(new HashChangeEvent('hashchange'));
    });
    expect(visibleNames()).toEqual(['guide.md', 'new.md']);
    expect((screen.getByRole('navigation', { name: /folder/i }))?.textContent).toMatch(/next-wave.*docs/);

    await user.type(screen.getByRole('searchbox'), 'new');
    expect((await screen.findByRole('status'))?.textContent).toContain('3 matches for “new”');
    expect(visibleNames()).toEqual(expect.arrayContaining(['new.md', 'new-here.txt', 'new-in-share.txt']));
  });

  it('downloads the share’s version with a plain link, only where the share has the file', () => {
    start();
    for (const name of ['synced.txt', 'changed-here.txt', 'changed-in-share.txt', 'new-in-share.txt', 'conflict.txt', 'deleted-here.txt']) {
      const link = within(rowOf(name)).getByRole('link', { name: /Download/ });
      expect(link.tagName).toBe('A');
      expect((link).getAttribute('href')).toBe(`/api/download?path=${encodeURIComponent(name)}`);
      expect((link).hasAttribute('download')).toBe(false);
    }
    for (const name of ['new-here.txt', 'deleted-in-share.txt', 'ignored.log']) expect(within(rowOf(name)).queryByRole('link', { name: /Download/ })).toBeNull();
  });

  it('pushes only what is on disk', () => {
    start();
    expect((within(rowOf('new-here.txt')).getByRole('button', { name: /Push new-here.txt/ }) as HTMLButtonElement).disabled).toBe(false);
    expect((within(rowOf('docs')).getByRole('button', { name: /Push docs/ }) as HTMLButtonElement).disabled).toBe(false);
    expect(within(rowOf('new-in-share.txt')).queryByRole('button', { name: /Push/ })).toBeNull();
    expect(within(rowOf('deleted-here.txt')).queryByRole('button', { name: /Push/ })).toBeNull();
  });

  it('asks for nothing but the state and the events on load', () => {
    const { server } = start();
    expect(server.requests.map((request) => `${request.method} ${request.path}`)).toEqual([]);
    expect(FakeEventSource.current.url).toBe('/api/events');
  });
});

describe('jobs', () => {
  it('syncs with the button, showing how many changes, and nothing starts a job by itself', async () => {
    const { server, user } = start();
    expect(server.sent('POST /api/sync')).toHaveLength(0);
    await user.click(screen.getByRole('button', { name: 'Sync 7 changes' }));
    expect(server.sent('POST /api/sync')[0]).toMatchObject({ body: { allowMassDelete: false, noDelete: false }, headers: { 'X-MySync': '1' } });
  });

  it('shows a job’s progress from the events, disables Sync and Rescan, and cancels', async () => {
    const { server, user } = start();
    FakeEventSource.emit('job', { event: 'started', job: job('sync'), result: null, error: null });
    FakeEventSource.emit('phase', { phase: 'uploading' });
    FakeEventSource.emit('planned', { direction: 'upload', files: 2, bytes: 1000 });
    FakeEventSource.emit('file-started', { direction: 'upload', path: 'docs/new.md' });
    FakeEventSource.emit('progress', { direction: 'upload', bytesDone: 250, bytesPerSecond: 100 });

    expect(screen.getByRole('heading', { name: 'Sync in progress' })).toBeTruthy();
    expect(screen.getByText('Step 2 of 4: uploading')).toBeTruthy();
    const bar = screen.getByRole('progressbar', { name: 'Uploading' });
    expect((bar).getAttribute('aria-valuenow')).toBe('250');
    expect((bar).getAttribute('aria-valuemax')).toBe('1000');
    expect(screen.getByText('docs/new.md', { selector: '.progress-current' })).toBeTruthy();
    expect((screen.getByRole('button', { name: SYNC }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole('button', { name: 'Rescan' }) as HTMLButtonElement).disabled).toBe(true);
    expect(screen.getByText('syncing…')).toBeTruthy();

    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(server.sent('POST /api/cancel')).toHaveLength(1);
    expect(screen.getByText(/Cancelling…/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Cancel' }) as HTMLButtonElement).disabled).toBe(true);

    FakeEventSource.emit('job', { event: 'cancelled', job: job('sync'), result: null, error: null });
    expect(screen.queryByRole('progressbar')).toBeNull();
    expect(screen.getByText('Sync cancelled. Nothing half-done was committed.')).toBeTruthy();
    await waitFor(() => expect(server.sent('GET /api/state')).toHaveLength(1));
  });

  it('shows how a sync ended', () => {
    start();
    const status = statusOf([entry('a.txt', 'synced')]);
    FakeEventSource.emit('job', { event: 'started', job: job('sync'), result: null, error: null });
    FakeEventSource.emit('job', {
      event: 'finished',
      job: job('sync'),
      error: null,
      result: { ...noResult, status, sync: { revision: 43, committed: true, uploaded: { files: 2, bytes: 1, storedBytes: 1 }, downloaded: { files: 1, bytes: 1, storedBytes: 1 }, deletedLocally: 1, deletedRemotely: 0, conflicts: [], skipped: [], warnings: [], resolved: [] } },
    });
    expect(screen.getByText('Sync finished: 2 uploaded · 1 downloaded · 1 deleted · the share is at revision 43')).toBeTruthy();
    expect(screen.getByRole('heading', { name: 'Everything is in sync.' })).toBeTruthy();
  });

  it('asks again after a mass-delete stop, and syncs with allowMassDelete', async () => {
    const entries = [...Array.from({ length: 12 }, (_, i) => entry(`gone-${i}.txt`, 'deleted-in-share')), entry('kept.txt', 'synced')];
    const { server, user } = start(stateOf(statusOf(entries)));
    FakeEventSource.emit('job', { event: 'failed', job: job('sync'), result: null, error: { code: 'Sync.MassDeleteBlocked', description: 'blocked', type: 'conflict' } });
    const dialog = screen.getByRole('alertdialog', { name: 'This sync would delete 12 of 13 files here' });
    const buttons = within(dialog).getAllByRole('button');
    expect(buttons.map((button) => button.textContent)).toEqual(['Cancel', 'Delete 12 files and sync']);
    await user.click(buttons[1]);
    expect(server.sent('POST /api/sync')[0].body).toEqual({ allowMassDelete: true, noDelete: false });
  });

  it('asks before a large first upload', async () => {
    const status = statusOf([entry('a.txt', 'new-here')], { shareEntryCount: 0, toUpload: { files: 1001, bytes: 5 } });
    const { server, user } = start(stateOf(status));
    await user.click(screen.getByRole('button', { name: SYNC }));
    expect(server.sent('POST /api/sync')).toHaveLength(0);
    await user.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Upload and sync' }));
    expect(server.sent('POST /api/sync')).toHaveLength(1);
  });

  it('disables Sync, Push and Publish while the last rescan failed, but not Download', async () => {
    const { user } = start(stateOf(statusOf(everyStatus()), { problem: { code: 'Storage.Unreachable', description: 'The storage account can’t be reached.', type: 'failure' } }));
    expect(screen.getByText('The storage account can’t be reached.')).toBeTruthy();
    expect((screen.getByRole('button', { name: SYNC }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole('button', { name: 'Rescan' }) as HTMLButtonElement).disabled).toBe(false);
    expect((within(rowOf('new-here.txt')).getByRole('button', { name: /Push/ }) as HTMLButtonElement).disabled).toBe(true);
    expect(within(rowOf('synced.txt')).getByRole('link', { name: /Download/ })).toBeTruthy();
    await user.click(screen.getByRole('tab', { name: /Publications/ }));
    expect((screen.getByRole('button', { name: 'Publish' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows the server’s refusal of a second job', async () => {
    const { server, user } = start();
    server.on('POST /api/rescan', () => ({ status: 409, body: { error: { code: 'Session.Busy', description: 'Wait for the sync to finish, or cancel it.', type: 'conflict' } } }));
    await user.click(screen.getByRole('button', { name: 'Rescan' }));
    expect(await screen.findByText('Wait for the sync to finish, or cancel it.')).toBeTruthy();
  });

  it('quits, and says the page has stopped', async () => {
    const { server, user } = start();
    await user.click(screen.getByRole('button', { name: 'Quit' }));
    expect(server.sent('POST /api/quit')).toHaveLength(1);
    expect(await screen.findByRole('heading', { name: 'mysync web has stopped' })).toBeTruthy();
  });
});

describe('conflicts', () => {
  it('shows both sides and resolves one, or all', async () => {
    const { server, user } = start();
    await user.click(within(rowOf('conflict.txt')).getByRole('button', { name: /Show the conflict/ }));
    const card = within(screen.getByRole('list', { name: 'Conflicts' })).getAllByRole('listitem')[0];
    expect((within(card).getByText('Yours, in this folder').parentElement)?.textContent).toContain('2.0 KB');
    expect((within(card).getByText('Theirs, in the share').parentElement)?.textContent).toMatch(/4\.0 KB.*ali@SERVER01 · revision 41/);
    await user.click(within(card).getByRole('button', { name: 'Keep mine' }));
    expect(server.sent('POST /api/resolve')[0].body).toEqual({ paths: ['conflict.txt'], all: false, keep: 'local' });
    await user.click(screen.getByRole('button', { name: 'Keep theirs for all' }));
    expect(server.sent('POST /api/resolve')[1].body).toEqual({ all: true, keep: 'remote' });
  });

  it('needs a sync before a conflict only the rescan found', async () => {
    const status = statusOf([entry('c.txt', 'conflict', { recorded: false })]);
    const { user } = start(stateOf(status));
    await user.click(screen.getByRole('tab', { name: /Conflicts/ }));
    expect(screen.getByText(/Sync first/)).toBeTruthy();
    expect((screen.getByRole('button', { name: 'Keep mine' }) as HTMLButtonElement).disabled).toBe(true);
    expect((screen.getByRole('button', { name: 'Keep mine for all' }) as HTMLButtonElement).disabled).toBe(true);
  });

  it('shows the diff in the monospaced face with a +/− column', async () => {
    const { server, user } = start();
    server.on('GET /api/diff', () => ({
      body: {
        shareId: 'x',
        items: [
          {
            path: 'conflict.txt',
            kind: 'modify/modify',
            local: null,
            remote: null,
            base: null,
            notes: ['HEAD has moved on.'],
            sections: [{ title: 'Yours → theirs', oldLabel: 'local', newLabel: 'remote', outcome: 'text', added: 1, removed: 1, description: null, hunks: [{ header: '@@ -1 +1 @@', lines: [{ op: ' ', text: 'same' }, { op: '-', text: 'mine\u001b[31m' }, { op: '+', text: 'theirs' }] }] }],
          },
        ],
      },
    }));
    await user.click(screen.getByRole('tab', { name: /Conflicts/ }));
    await user.click(screen.getByRole('button', { name: 'Diff' }));
    const table = await screen.findByRole('table', { name: 'Changed lines' });
    expect(server.sent('GET /api/diff')[0].path).toBe('/api/diff?path=conflict.txt');
    const lines = within(table).getAllByRole('row');
    expect(lines.map((line) => line.className.trim())).toEqual(['diff-line hunk', 'diff-line context', 'diff-line remove', 'diff-line add']);
    expect((lines[2])?.textContent).toContain('−mine␛[31m');
    expect((lines[3])?.textContent).toContain('+theirs');
    expect(screen.getByText('HEAD has moved on.')).toBeTruthy();
  });
});

describe('push', () => {
  const pushed: PushResultDto = {
    shareId: 'id',
    shareName: 'logs',
    target: 'laptop/20261207-101500Z',
    revision: 2,
    committed: true,
    created: true,
    files: 1,
    bytes: 1024,
    uploaded: { files: 1, bytes: 1024, storedBytes: 512 },
    alreadyStored: { files: 0, bytes: 0, storedBytes: 0 },
    skipped: [],
    warnings: [],
    pullCommand: 'mysync pull logs',
    deleteCommand: 'mysync delete logs --yes',
  };

  it('refuses the folder’s own share, pushes to another, and hands off the commands', async () => {
    const { server, user } = start();
    await user.click(within(rowOf('new-here.txt')).getByRole('button', { name: /Push/ }));
    const dialog = within(screen.getByRole('dialog', { name: 'Push to another share' }));
    expect((dialog.getByLabelText('Item') as HTMLInputElement).value).toBe('new-here.txt');
    expect((dialog.getByLabelText('Item')).hasAttribute('readonly')).toBe(true);
    expect(dialog.getByText(/<this machine>\/<UTC time>\/new-here.txt/)).toBeTruthy();
    const push = dialog.getByRole('button', { name: 'Push' });
    expect((push as HTMLButtonElement).disabled).toBe(true);

    const share = dialog.getByLabelText(/Share name/);
    await user.type(share, 'next-wave');
    expect(dialog.getByText(/already syncs with that share/)).toBeTruthy();
    expect((push as HTMLButtonElement).disabled).toBe(true);

    await user.clear(share);
    await user.type(share, 'logs');
    await user.click(dialog.getByRole('checkbox', { name: /Create the share/ }));
    await user.click(push);
    expect(server.sent('POST /api/push')[0].body).toEqual({ path: 'new-here.txt', share: 'logs', create: true });
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());

    FakeEventSource.emit('job', { event: 'finished', job: job('push', { pushPath: 'new-here.txt', pushShare: 'logs' }), result: { ...noResult, push: pushed }, error: null });
    const done = within(screen.getByRole('dialog', { name: 'Created logs and pushed' }));
    expect(done.getByText('mysync pull logs')).toBeTruthy();
    expect(done.getByText('mysync delete logs --yes')).toBeTruthy();
    expect(done.getByRole('button', { name: 'Copy: Get them with' })).toBeTruthy();
    expect(done.getByRole('button', { name: 'Copy: Then remove it' })).toBeTruthy();
  });

  it('shows the server’s refusal in the dialog', async () => {
    const { server, user } = start();
    server.on('POST /api/push', () => ({ status: 400, body: { error: { code: 'Session.NothingOnDisk', description: 'Nothing on disk to push.', type: 'validation' } } }));
    await user.click(within(rowOf('new-here.txt')).getByRole('button', { name: /Push/ }));
    await user.type(screen.getByLabelText(/Share name/), 'logs{Enter}');
    expect(await screen.findByText('Nothing on disk to push.')).toBeTruthy();
  });
});

describe('publications', () => {
  const publication: PublicationDto = {
    id: '4fQ9xK2mT7bV1nR8sL3pZa',
    status: 'published',
    title: 'Q3 reports',
    revision: 40,
    files: 3,
    bytes: 3000,
    createdUtc: '2026-12-01T10:00:00Z',
    createdBy: 'usman@LAPTOP',
    publishAccount: 'pub',
    url: 'https://pub.example/p/4fQ9xK2mT7bV1nR8sL3pZa/',
    folderUrl: 'https://pub.example/p/4fQ9xK2mT7bV1nR8sL3pZa/',
    shellCommand: "curl -fsSL 'https://pub.example/p/x/download.sh' | sh",
    powerShellCommand: "irm 'https://pub.example/p/x/download.ps1' | iex",
  };

  function withPublications(server: FakeServer) {
    server.on('GET /api/publications', () => ({ body: { shareId: 'x', publications: [publication] } }));
  }

  it('reads them only when the screen opens, then shows links and commands to copy', async () => {
    const { server, user } = start();
    withPublications(server);
    expect(server.sent('GET /api/publications')).toHaveLength(0);
    await user.click(screen.getByRole('tab', { name: /Publications/ }));
    expect(server.sent('GET /api/publications')).toHaveLength(1);
    await user.click(await screen.findByRole('button', { name: 'Link and commands' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Q3 reports' }));
    expect(dialog.getByText(publication.url)).toBeTruthy();
    expect(dialog.getByRole('button', { name: 'Copy: Download everything (macOS, Linux)' })).toBeTruthy();
    expect(dialog.getByRole('button', { name: 'Copy: Download everything (Windows)' })).toBeTruthy();
  });

  it('publishes with a title, saying what isn’t synced yet', async () => {
    const { server, user } = start();
    withPublications(server);
    await user.click(screen.getByRole('tab', { name: /Publications/ }));
    await user.click(screen.getByRole('button', { name: 'Publish' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Publish a public copy' }));
    expect(dialog.getByText('7 changes here aren’t synced yet, so they won’t be in it.')).toBeTruthy();
    await user.type(dialog.getByLabelText('Title'), 'Week 49');
    await user.click(dialog.getByRole('button', { name: 'Publish' }));
    expect(server.sent('POST /api/publish')[0].body).toEqual({ title: 'Week 49' });
  });

  it('unpublishes after a confirmation', async () => {
    const { server, user } = start();
    withPublications(server);
    await user.click(screen.getByRole('tab', { name: /Publications/ }));
    await user.click(await screen.findByRole('button', { name: 'Unpublish' }));
    expect(server.sent('POST /api/unpublish')).toHaveLength(0);
    await user.click(within(screen.getByRole('alertdialog', { name: 'Take down Q3 reports?' })).getByRole('button', { name: 'Unpublish' }));
    expect(server.sent('POST /api/unpublish')[0].body).toEqual({ publishId: publication.id });
  });
});

describe('notes', () => {
  const notes: NoteDto[] = [
    { id: '20261206-052901123Z-a1b2c3d4', shortId: 'a1b2c3d4', createdUtc: '2026-12-06T05:29:01Z', author: 'ali@SERVER01', revision: 41, text: 'Deployed build 412.\nRolled back at 6.' },
    { id: '20261205-052901123Z-00ff00ff', shortId: '00ff00ff', createdUtc: '2026-12-05T05:29:01Z', author: 'usman@LAPTOP', revision: 40, text: 'Older note' },
  ];

  function withNotes(server: FakeServer) {
    server.on('GET /api/notes', () => ({ body: { shareId: 'x', shareName: 'next-wave', total: notes.length, notes, warnings: [] } }));
    server.on('POST /api/notes', (request) => ({ status: 201, body: { shareId: 'x', shareName: 'next-wave', note: { ...notes[0], id: 'new', shortId: 'deadbeef', text: (request.body as { text: string }).text } } }));
    server.on('POST /api/notes/delete', () => ({ body: { id: notes[1].id, shortId: notes[1].shortId } }));
  }

  it('reads them only when the screen opens, and shows the selected one in full', async () => {
    const { server, user } = start();
    withNotes(server);
    expect(server.sent('GET /api/notes')).toHaveLength(0);
    await user.click(screen.getByRole('tab', { name: /Notes/ }));
    expect(await screen.findByText(/2 notes on next-wave, newest first · everyone with the share sees them/)).toBeTruthy();
    const full = screen.getByRole('article', { name: 'Note a1b2c3d4' });
    expect(full.querySelector('.note-text')?.textContent).toBe('Deployed build 412.\nRolled back at 6.');
    await user.click(screen.getByText('Older note', { selector: '.item-title' }));
    expect(screen.getByRole('article', { name: 'Note 00ff00ff' })).toBeTruthy();
  });

  it('adds one with a count, and deletes one after a confirmation', async () => {
    const { server, user } = start();
    withNotes(server);
    await user.click(screen.getByRole('tab', { name: /Notes/ }));
    await user.click(await screen.findByRole('button', { name: 'Add a note' }));
    const dialog = within(screen.getByRole('dialog', { name: 'Add a note to next-wave' }));
    await user.click(dialog.getByRole('button', { name: 'Add note' }));
    expect(dialog.getByText('Type the note first, or press Esc.')).toBeTruthy();
    await user.type(dialog.getByLabelText('Note'), 'Hello');
    expect(dialog.getByText('5 / 16,384')).toBeTruthy();
    await user.click(dialog.getByRole('button', { name: 'Add note' }));
    expect(server.sent('POST /api/notes')[0].body).toEqual({ text: 'Hello' });
    expect(await screen.findByText('Added note deadbeef to next-wave.')).toBeTruthy();
    await waitFor(() => expect(server.sent('GET /api/notes')).toHaveLength(2));

    await user.click(screen.getByText('Older note', { selector: '.item-title' }));
    await user.click(screen.getByRole('button', { name: 'Delete' }));
    expect(server.sent('POST /api/notes/delete')).toHaveLength(0);
    await user.click(within(screen.getByRole('alertdialog', { name: 'Delete this note?' })).getByRole('button', { name: 'Delete note' }));
    expect(server.sent('POST /api/notes/delete')[0].body).toEqual({ id: notes[1].id });
  });
});

describe('the keyboard', () => {
  it('has the TUI’s keys when no field has focus', async () => {
    const { server, user } = start();
    withEmpty(server);
    await user.keyboard('c');
    expect((screen.getByRole('tab', { name: /Conflicts/ })).getAttribute('aria-selected')).toBe('true');
    await user.keyboard('{Escape}');
    expect((screen.getByRole('tab', { name: /Files/ })).getAttribute('aria-selected')).toBe('true');
    await user.keyboard('P');
    expect((screen.getByRole('tab', { name: /Publications/ })).getAttribute('aria-selected')).toBe('true');
    await user.keyboard('n');
    expect(await screen.findByRole('dialog', { name: 'Publish a public copy' })).toBeTruthy();
    await user.keyboard('{Escape}');
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    await user.keyboard('{Escape}r');
    expect(server.sent('POST /api/rescan')).toHaveLength(1);
    await user.keyboard('s');
    expect(server.sent('POST /api/sync')).toHaveLength(1);
  });

  it('types into a field instead', async () => {
    const { server, user } = start();
    await user.keyboard('/');
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('searchbox')));
    await user.keyboard('sync');
    expect((screen.getByRole('searchbox') as HTMLInputElement).value).toBe('sync');
    expect(server.sent('POST /api/sync')).toHaveLength(0);
  });

  it('lists every key from the same table, with ?', async () => {
    const { user } = start();
    await user.keyboard('?');
    const dialog = within(screen.getByRole('dialog', { name: 'Keys' }));
    expect((dialog.getByRole('region', { name: 'Conflicts' }))?.textContent).toMatch(/mKeep mine/);
    expect((dialog.getByRole('region', { name: 'Files' }))?.textContent).toMatch(/gDownload the share’s version/);
  });

  it('moves through the files and downloads with g', async () => {
    const assign = vi.fn();
    vi.stubGlobal('location', { ...window.location, assign, hash: '' });
    const { user } = start(stateOf(statusOf([entry('a.txt', 'synced'), entry('b.txt', 'new-here')])));
    await user.keyboard('jg');
    expect(assign).toHaveBeenCalledWith('/api/download?path=a.txt');
    await user.keyboard('jg');
    expect(assign).toHaveBeenCalledTimes(1);
  });
});

describe('the helpers', () => {
  it('count the mass-delete sides as the TUI does', () => {
    const status: StatusDto = statusOf([entry('a', 'deleted-in-share'), entry('b', 'deleted-here'), entry('c', 'new-here'), entry('d', 'synced')]);
    expect(massDeleteCounts(status)).toEqual({ here: 1, files: 3, fromShare: 1, shared: 3 });
  });

  it('say nothing for a rescan that worked', () => {
    expect(endedNotice({ event: 'finished', job: job('rescan'), result: noResult, error: null })).toBeNull();
    expect(endedNotice({ event: 'failed', job: job('rescan'), result: null, error: { code: 'x', description: 'y', type: 'failure' } })).toBeNull();
  });
});

function withEmpty(server: FakeServer) {
  server.on('GET /api/publications', () => ({ body: { shareId: 'x', publications: [] } }));
}
