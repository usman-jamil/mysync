import { conflictIcon, notesIcon, quitIcon, rescanIcon, storageIcon, syncIcon } from '@mysync/site-icons';
import { Favicon, Page, PageContent, PageFooter, PageHeader, ThemeSwitcher, Wordmark } from '@mysync/site-ui';
import { Banner, Button, Tabs } from '@mysync/site-ui/controls';
import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { api, type ApiResult } from '../api/client';
import type { JobEventDto, NoteDto, PublicationDto, PublishResultDto, PushResultDto, StatusDto } from '../api/types';
import { useSite } from '../api/use-site';
import { age, plural } from '../lib/format';
import { bindingFor, type KeyAction, type Screen } from '../lib/keys';
import { Activity } from './activity';
import { Conflicts } from './conflicts';
import {
  AddNoteDialog,
  DeleteNoteDialog,
  HelpDialog,
  LargeUploadDialog,
  MassDeleteDialog,
  PublicationLinks,
  PublishDialog,
  PublishedDialog,
  PushDialog,
  PushedDialog,
  QuitDialog,
  UnpublishDialog,
} from './dialogs';
import { Files } from './files';
import type { KeyHandlers } from './hooks';
import { Notes } from './notes';
import { Progress } from './progress';
import { Publications } from './publications';
import { THEME_STORAGE_KEY } from './theme';

/** The CLI's thresholds for asking before a first upload (SyncCommands.LargeFileCount / LargeTotalBytes). */
export const LARGE_FILE_COUNT = 1000;
export const LARGE_TOTAL_BYTES = 2 ** 30;

type DialogState =
  | { kind: 'help' }
  | { kind: 'push'; path: string }
  | { kind: 'pushed'; result: PushResultDto }
  | { kind: 'publish' }
  | { kind: 'published'; result: PublishResultDto }
  | { kind: 'links'; publication: PublicationDto }
  | { kind: 'unpublish'; publication: PublicationDto }
  | { kind: 'add-note' }
  | { kind: 'delete-note'; note: NoteDto }
  | { kind: 'mass-delete'; here: number; files: number; fromShare: number; shared: number }
  | { kind: 'large-upload'; files: number; bytes: number }
  | { kind: 'quit' };

interface Notice {
  tone: 'info' | 'warning' | 'error';
  text: string;
}

export function App() {
  const [site, { markCancelling }] = useSite();
  const [screen, setScreen] = useState<Screen>('files');
  const [dialog, setDialog] = useState<DialogState | null>(null);
  const [notice, setNotice] = useState<Notice | null>(null);
  const [stopped, setStopped] = useState(false);
  const [conflictFocus, setConflictFocus] = useState<string | null>(null);
  const [noteHighlight, setNoteHighlight] = useState<string | null>(null);
  const [localNotes, setLocalNotes] = useState(0);
  const [scannedAt, setScannedAt] = useState<string | null>(null);
  const screenKeys = useRef<KeyHandlers>({});

  const state = site.state;
  const status = state?.status ?? null;
  const running = state?.running ?? null;
  const busy = running !== null;
  const blocked = state?.problem !== null && state?.problem !== undefined;
  const shareName = status?.names[0] ?? state?.share.shareName ?? state?.share.shareId ?? 'mysync';

  useEffect(() => {
    if (status) setScannedAt(new Date().toISOString());
  }, [status]);

  useEffect(() => {
    document.title = `${shareName} · mysync`;
  }, [shareName]);

  const report = useCallback((result: ApiResult<unknown>) => {
    if (!result.ok) setNotice({ tone: 'error', text: result.error.description });
    return result;
  }, []);

  const startSync = useCallback(
    (options: { allowMassDelete?: boolean; confirmed?: boolean } = {}) => {
      if (!status || busy || blocked) return;
      const upload = status.toUpload;
      if (!options.confirmed && !options.allowMassDelete && status.shareEntryCount === 0 && (upload.files > LARGE_FILE_COUNT || upload.bytes > LARGE_TOTAL_BYTES)) {
        setDialog({ kind: 'large-upload', files: upload.files, bytes: upload.bytes });
        return;
      }
      setNotice(null);
      void api.sync(options.allowMassDelete ?? false).then(report);
    },
    [status, busy, blocked, report],
  );

  const rescan = useCallback(() => {
    if (busy) return;
    setNotice(null);
    void api.rescan().then(report);
  }, [busy, report]);

  const cancel = useCallback(() => {
    if (!running || running.cancelling) return;
    markCancelling();
    void api.cancel().then(report);
  }, [running, markCancelling, report]);

  const quit = useCallback(() => {
    void api.quit().then((result) => {
      if (result.ok) setStopped(true);
      else report(result);
    });
  }, [report]);

  const resolve = useCallback(
    (keep: 'local' | 'remote', paths: string[] | 'all') => {
      if (busy) return;
      setNotice(null);
      void api.resolve(keep, paths).then(report);
    },
    [busy, report],
  );

  // How a job ended: a banner, the push hand-off, the publication's links, or the mass-delete question.
  useEffect(() => {
    const ended = site.ended?.event;
    if (!ended) return;
    const next = endedNotice(ended);
    if (ended.event === 'failed' && ended.error?.code === 'Sync.MassDeleteBlocked' && status) {
      setDialog({ kind: 'mass-delete', ...massDeleteCounts(status) });
      return;
    }
    if (ended.event === 'finished' && ended.result?.push) setDialog({ kind: 'pushed', result: ended.result.push });
    if (ended.event === 'finished' && ended.result?.publish) setDialog({ kind: 'published', result: ended.result.publish });
    if (next) setNotice(next);
  }, [site.ended?.seq]); // eslint-disable-line react-hooks/exhaustive-deps

  const openScreen = useCallback((next: Screen) => {
    setScreen(next);
    if (next !== 'conflicts') setConflictFocus(null);
  }, []);

  const runGlobal = useCallback(
    (action: KeyAction) => {
      switch (action) {
        case 'rescan':
          return rescan();
        case 'sync':
          return startSync();
        case 'conflicts':
        case 'publications':
        case 'notes':
        case 'activity':
          return openScreen(action);
        case 'help':
          return setDialog({ kind: 'help' });
        case 'search':
          openScreen('files');
          return window.setTimeout(() => document.querySelector<HTMLInputElement>('.search input')?.focus());
        case 'back':
          if (running) return cancel();
          if (screen !== 'files') return openScreen('files');
          return;
        default:
          return;
      }
    },
    [rescan, startSync, openScreen, running, cancel, screen],
  );

  // The keys of mysync tui, when no field has focus and no dialog is open (lib/keys.ts).
  const keyState = useRef({ screen, dialog, runGlobal });
  keyState.current = { screen, dialog, runGlobal };
  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      const { screen: open, dialog: shown, runGlobal: global } = keyState.current;
      if (event.defaultPrevented || event.ctrlKey || event.metaKey || event.altKey || shown) return;
      const target = event.target instanceof HTMLElement ? event.target : null;
      if (target?.closest('input, textarea, select, [contenteditable="true"]')) return;
      if ((event.key === 'Enter' || event.key === ' ') && target?.closest('button, a, summary')) return;
      const binding = bindingFor(event.key, open);
      if (!binding) return;
      event.preventDefault();
      const handler = screenKeys.current[binding.action];
      if (handler && handler() !== false) return;
      global(binding.action);
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, []);

  const own = useMemo(() => ({ id: status?.shareId ?? state?.share.shareId ?? '', names: status?.names ?? (state?.share.shareName ? [state.share.shareName] : []) }), [status, state]);

  if (stopped) {
    return (
      <Page>
        <Favicon />
        <PageHeader title="mysync web has stopped" actions={<ThemeSwitcher storageKey={THEME_STORAGE_KEY} />} />
        <PageContent>
          <p>You can close this tab. Run mysync web in the folder again to come back.</p>
        </PageContent>
      </Page>
    );
  }

  const meta = state ? (
    <>
      <span className="header-path" title={state.share.folderPath}>
        {state.share.folderPath}
      </span>
      {status ? (
        <>
          <span aria-hidden="true">·</span>
          <span>
            revision {status.headRevision}
            {status.headUpdatedBy ? ` · last changed by ${status.headUpdatedBy}` : ''}
          </span>
        </>
      ) : null}
      <span aria-hidden="true">·</span>
      <span aria-live="polite">{scanLine(running?.job.kind, scannedAt)}</span>
    </>
  ) : undefined;

  const pending = status?.pendingChanges ?? 0;
  const actions = (
    <div className="header-actions">
      <Button icon={rescanIcon} onClick={rescan} disabled={busy || !state}>
        Rescan
      </Button>
      <Button variant="primary" icon={syncIcon} onClick={() => startSync()} disabled={busy || blocked || !status}>
        {pending > 0 ? `Sync ${plural(pending, 'change')}` : 'Sync'}
      </Button>
      <Button variant="quiet" icon={quitIcon} onClick={() => (running ? setDialog({ kind: 'quit' }) : quit())}>
        Quit
      </Button>
      <ThemeSwitcher storageKey={THEME_STORAGE_KEY} />
    </div>
  );

  const conflictCount = status?.conflicts ?? 0;
  const noteCount = status?.noteCount ?? undefined;

  return (
    <Page>
      <Favicon />
      <PageHeader title={shareName} meta={meta} actions={actions} />
      <PageContent>
        {state && !site.connected ? <Banner tone="error">The page lost mysync web. If it was stopped, run it again; otherwise this page reconnects by itself.</Banner> : null}
        {state?.problem ? (
          <Banner tone="error">
            <p>{state.problem.description}</p>
            <p>Sync, Push and Publish wait until a rescan works.</p>
          </Banner>
        ) : null}
        {notice ? (
          <Banner tone={notice.tone} onDismiss={() => setNotice(null)}>
            {notice.text}
          </Banner>
        ) : null}
        {running && running.job.kind !== 'rescan' && running.job.kind !== 'unpublish' ? <Progress running={running} onCancel={cancel} /> : null}

        {!state ? <p className="muted">Connecting to mysync web…</p> : null}
        {state ? (
          <>
            <Tabs
              label="Views"
              value={screen}
              onChange={openScreen}
              panelId="screen"
              tabs={[
                { value: 'files', label: 'Files', icon: storageIcon },
                { value: 'conflicts', label: 'Conflicts', icon: conflictIcon, count: conflictCount },
                { value: 'publications', label: 'Publications' },
                { value: 'notes', label: 'Notes', icon: notesIcon, count: noteCount },
                { value: 'activity', label: 'Activity' },
              ]}
            />
            <div id="screen" role="tabpanel" className="screen">
              {screen === 'files' && status ? (
                <Files
                  status={status}
                  keys={screenKeys}
                  blocked={blocked}
                  onPush={(path) => !busy && setDialog({ kind: 'push', path })}
                  onShowConflict={(path) => {
                    setConflictFocus(path);
                    setScreen('conflicts');
                  }}
                />
              ) : null}
              {screen === 'files' && !status && !blocked ? <p className="muted">Scanning the folder…</p> : null}
              {screen === 'conflicts' && status ? <Conflicts status={status} api={api} keys={screenKeys} busy={busy} focus={conflictFocus} onResolve={resolve} /> : null}
              {screen === 'publications' ? (
                <Publications
                  api={api}
                  keys={screenKeys}
                  version={site.publicationsVersion}
                  busy={busy}
                  blocked={blocked || !status}
                  onPublish={() => setDialog({ kind: 'publish' })}
                  onOpen={(publication) => setDialog({ kind: 'links', publication })}
                  onUnpublish={(publication) => setDialog({ kind: 'unpublish', publication })}
                />
              ) : null}
              {screen === 'notes' ? (
                <Notes api={api} keys={screenKeys} share={shareName} version={site.notesVersion + localNotes} highlight={noteHighlight} onAdd={() => setDialog({ kind: 'add-note' })} onDelete={(note) => setDialog({ kind: 'delete-note', note })} />
              ) : null}
              {screen === 'activity' ? <Activity activity={state.activity} /> : null}
            </div>
          </>
        ) : null}
      </PageContent>
      <PageFooter>
        <Wordmark size={14}>{state?.share.mysyncVersion}</Wordmark>
        {status ? (
          <>
            <span aria-hidden="true">·</span>
            <span>
              storage {status.storage.account}/{status.storage.container}
              {status.compression === 'gzip' ? ' · gzip' : ''}
            </span>
          </>
        ) : null}
        <span aria-hidden="true">·</span>
        <button type="button" className="link-button" onClick={() => setDialog({ kind: 'help' })}>
          Keys (?)
        </button>
      </PageFooter>

      {renderDialog()}
    </Page>
  );

  function renderDialog() {
    if (!dialog) return null;
    const close = () => setDialog(null);
    switch (dialog.kind) {
      case 'help':
        return <HelpDialog onClose={close} />;
      case 'push':
        return <PushDialog path={dialog.path} own={own} onClose={close} onPush={(share, create) => api.push(dialog.path, share, create)} />;
      case 'pushed':
        return <PushedDialog result={dialog.result} onClose={close} />;
      case 'publish':
        return status ? (
          <PublishDialog share={shareName} revision={status.headRevision} files={status.shareEntryCount} unsynced={status.pendingChanges} defaultTitle={folderName(state?.share.folderPath ?? '')} onClose={close} onPublish={(title) => api.publish(title)} />
        ) : null;
      case 'published':
        return <PublishedDialog result={dialog.result} onClose={close} />;
      case 'links':
        return <PublicationLinks publication={dialog.publication} onClose={close} />;
      case 'unpublish':
        return (
          <UnpublishDialog
            publication={dialog.publication}
            onClose={close}
            onConfirm={() => {
              close();
              void api.unpublish(dialog.publication.id).then(report);
            }}
          />
        );
      case 'add-note':
        return (
          <AddNoteDialog
            share={shareName}
            onClose={close}
            onAdd={async (text) => {
              const result = await api.addNote(text);
              if (result.ok) {
                setNoteHighlight(result.value.note.id);
                setLocalNotes((n) => n + 1);
                setNotice({ tone: 'info', text: `Added note ${result.value.note.shortId} to ${shareName}.` });
              }
              return result;
            }}
          />
        );
      case 'delete-note':
        return (
          <DeleteNoteDialog
            note={dialog.note}
            onClose={close}
            onDelete={() => {
              close();
              void api.deleteNote(dialog.note.id).then((result) => {
                report(result);
                if (result.ok) {
                  setLocalNotes((n) => n + 1);
                  setNotice({ tone: 'info', text: `Deleted note ${dialog.note.shortId}.` });
                }
              });
            }}
          />
        );
      case 'mass-delete':
        return (
          <MassDeleteDialog
            {...dialog}
            onClose={close}
            onConfirm={() => {
              close();
              startSync({ allowMassDelete: true });
            }}
          />
        );
      case 'large-upload':
        return (
          <LargeUploadDialog
            files={dialog.files}
            bytes={dialog.bytes}
            onClose={close}
            onConfirm={() => {
              close();
              startSync({ confirmed: true });
            }}
          />
        );
      case 'quit':
        return (
          <QuitDialog
            running={running?.job.name ?? null}
            onClose={close}
            onQuit={() => {
              close();
              quit();
            }}
          />
        );
    }
  }
}

function folderName(path: string): string {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return parts[parts.length - 1] ?? path;
}

const DOING: Record<string, string> = { rescan: 'scanning…', sync: 'syncing…', resolve: 'resolving…', push: 'pushing…', publish: 'publishing…', unpublish: 'unpublishing…' };

function scanLine(job: string | undefined, scannedAt: string | null): string {
  if (job) return DOING[job] ?? `${job}…`;
  return scannedAt ? `scanned ${age(scannedAt)}` : 'not scanned yet';
}

/** The TUI's mass-delete counts: which side would lose more than half. */
export function massDeleteCounts(status: StatusDto) {
  const files = status.entries.filter((entry) => !entry.isFolder);
  return {
    here: status.entries.filter((entry) => entry.status === 'deleted-in-share').length,
    files: files.filter((entry) => entry.onDisk).length,
    fromShare: status.entries.filter((entry) => entry.status === 'deleted-here').length,
    shared: files.filter((entry) => entry.status !== 'new-here').length,
  };
}

/** The banner for how a job ended; none for a rescan that worked. */
export function endedNotice(event: JobEventDto): Notice | null {
  const name = event.job.name;
  const title = name.length === 0 ? name : name[0].toUpperCase() + name.slice(1);
  if (event.event === 'cancelled') return { tone: 'info', text: `${title} cancelled. Nothing half-done was committed.` };
  if (event.event === 'failed') return event.job.kind === 'rescan' ? null : { tone: 'error', text: event.error?.description ?? `${title} failed.` };
  if (event.event !== 'finished') return null;
  const result = event.result;
  if (result?.sync) {
    const sync = result.sync;
    const parts = [`${sync.uploaded.files.toLocaleString()} uploaded`, `${sync.downloaded.files.toLocaleString()} downloaded`, `${(sync.deletedLocally + sync.deletedRemotely).toLocaleString()} deleted`];
    if (sync.resolved.length > 0) parts.unshift(`${plural(sync.resolved.length, 'conflict')} resolved`);
    const left = [sync.conflicts.length > 0 ? `${plural(sync.conflicts.length, 'conflict')} left as they are` : null, sync.skipped.length > 0 ? `${sync.skipped.length.toLocaleString()} skipped` : null].filter(Boolean);
    return {
      tone: left.length > 0 ? 'warning' : 'info',
      text: `${title} finished: ${parts.join(' · ')} · the share is at revision ${sync.revision}${left.length > 0 ? ` · ${left.join(' · ')}` : ''}`,
    };
  }
  if (result?.push) {
    const push = result.push;
    return { tone: 'info', text: `${push.created ? `Created ${push.shareName ?? push.shareId} and pushed` : 'Pushed'} ${plural(push.files, 'file')} to ${push.shareName ?? push.shareId}${push.pullCommand ? ` · get them with: ${push.pullCommand}` : ''}` };
  }
  if (result?.publish) return { tone: result.publish.verified ? 'info' : 'warning', text: `Published ${result.publish.title}: ${result.publish.url}` };
  if (result?.unpublish) return { tone: 'info', text: `Unpublished ${result.unpublish.publishId}: the link no longer works.` };
  return null;
}

export default App;
