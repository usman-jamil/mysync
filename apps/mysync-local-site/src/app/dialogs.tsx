import { addIcon, alertIcon, notesIcon, pushIcon, quitIcon, terminalIcon } from '@mysync/site-icons';
import { CopyButton, formatBytes } from '@mysync/site-ui';
import { Button, Checkbox, Dialog, TextArea, TextField } from '@mysync/site-ui/controls';
import { type ReactNode, useState } from 'react';
import type { ApiResult } from '../api/client';
import type { NoteDto, PublicationDto, PublishResultDto, PushResultDto } from '../api/types';
import { plural } from '../lib/format';
import { KEYS, keyLabel, type Screen } from '../lib/keys';

/** A command with a copy button, in the monospaced face. */
export function Command({ label, command }: { label: string; command: string }) {
  return (
    <div className="command-row">
      <span className="command-label">{label}</span>
      <div className="command">
        <code>{command}</code>
        <CopyButton text={command} label={`Copy: ${label}`} className="small" />
      </div>
    </div>
  );
}

/** A confirmation: Cancel first, the action last, nothing happens on Enter alone. */
export function Confirm({ title, children, action, destructive = false, onConfirm, onClose }: { title: string; children: ReactNode; action: string; destructive?: boolean; onConfirm: () => void; onClose: () => void }) {
  return (
    <Dialog
      role="alertdialog"
      title={title}
      icon={destructive ? alertIcon : undefined}
      onClose={onClose}
      actions={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant={destructive ? 'destructive' : 'primary'} onClick={onConfirm}>
            {action}
          </Button>
        </>
      }
    >
      {children}
    </Dialog>
  );
}

const SHARE_NAME = /^[a-z0-9](?:[a-z0-9-]{1,38})[a-z0-9]$/;
const SHARE_ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/;

/** What a typed share is: an error to show, or nothing. Mirrors ShareReference's rules; the server checks again. */
export function shareError(text: string, own: { id: string; names: string[] }): string | undefined {
  const value = text.trim().toLowerCase();
  if (value === '') return undefined;
  if (value === own.id || own.names.includes(value)) return 'This folder already syncs with that share. Choose another share, or use Sync.';
  if (SHARE_ID.test(value)) return undefined;
  if (!SHARE_NAME.test(value)) return 'A share name is 3–40 of a–z, 0–9 and -, starting and ending with a letter or digit (or a share ID).';
  return undefined;
}

/** Where a push lands: `<host>/<UTC time>/<item>`, as PushTarget builds it. */
function landing(path: string): string {
  const name = path.split('/').pop() ?? path;
  return `<this machine>/<UTC time>/${name}`;
}

export function PushDialog({ path, own, onPush, onClose }: { path: string; own: { id: string; names: string[] }; onPush: (share: string, create: boolean) => Promise<ApiResult<unknown>>; onClose: () => void }) {
  const [share, setShare] = useState('');
  const [create, setCreate] = useState(false);
  const [busy, setBusy] = useState(false);
  const [serverError, setServerError] = useState<string>();
  const error = shareError(share, own);
  const ready = share.trim() !== '' && !error && !busy;

  const submit = async () => {
    if (!ready) return;
    setBusy(true);
    const result = await onPush(share.trim().toLowerCase(), create);
    setBusy(false);
    if (result.ok) onClose();
    else setServerError(result.error.description);
  };

  return (
    <Dialog
      title="Push to another share"
      icon={pushIcon}
      onClose={onClose}
      actions={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" icon={pushIcon} onClick={() => void submit()} disabled={!ready} busy={busy}>
            Push
          </Button>
        </>
      }
    >
      <p>Adds a copy to another share, in a folder of its own. Nothing here changes, and this folder’s share isn’t touched.</p>
      <TextField label="Item" value={path} readOnly />
      <TextField
        label="Share name"
        value={share}
        onChange={(value) => {
          setShare(value);
          setServerError(undefined);
        }}
        error={error ?? serverError}
        maxLength={40}
        required
        onEnter={() => void submit()}
        hint="A share name or ID; not this folder’s own share."
      />
      <Checkbox label="Create the share if it doesn’t exist" checked={create} onChange={setCreate} />
      <p className="muted">
        Lands in <code>{landing(path)}</code>
      </p>
    </Dialog>
  );
}

export function PushedDialog({ result, onClose }: { result: PushResultDto; onClose: () => void }) {
  const share = result.shareName ?? result.shareId ?? '';
  return (
    <Dialog title={result.created ? `Created ${share} and pushed` : `Pushed to ${share}`} icon={pushIcon} onClose={onClose} actions={<Button variant="primary" onClick={onClose}>Done</Button>}>
      <p>
        {plural(result.files, 'file')} ({formatBytes(result.bytes)}) in <code>{result.target}</code>.
      </p>
      {result.pullCommand ? <Command label="Get them with" command={result.pullCommand} /> : <p className="muted">Get them with mysync pull {share} and the folder {result.target}/.</p>}
      {result.deleteCommand ? <Command label="Then remove it" command={result.deleteCommand} /> : null}
      {result.warnings.map((warning) => (
        <p key={warning} className="muted">
          {warning}
        </p>
      ))}
    </Dialog>
  );
}

export function PublishDialog({ share, revision, files, unsynced, defaultTitle, onPublish, onClose }: { share: string; revision: number; files: number; unsynced: number; defaultTitle: string; onPublish: (title: string) => Promise<ApiResult<unknown>>; onClose: () => void }) {
  const [title, setTitle] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const submit = async () => {
    setBusy(true);
    const result = await onPublish(title.trim());
    setBusy(false);
    if (result.ok) onClose();
    else setError(result.error.description);
  };
  return (
    <Dialog
      title="Publish a public copy"
      onClose={onClose}
      actions={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" onClick={() => void submit()} busy={busy}>
            Publish
          </Button>
        </>
      }
    >
      <p>
        <strong>{share}</strong> <span className="muted">revision {revision} · {plural(files, 'file')}</span>
      </p>
      <p>Anyone with the link can browse and download it, until you unpublish it.</p>
      {unsynced > 0 ? <p className="warning-text">{plural(unsynced, 'change')} here aren’t synced yet, so they won’t be in it.</p> : null}
      <TextField label="Title" value={title} onChange={setTitle} placeholder={defaultTitle} maxLength={200} error={error} onEnter={() => void submit()} />
    </Dialog>
  );
}

export function PublicationLinks({ publication, onClose }: { publication: Pick<PublicationDto, 'title' | 'url' | 'status' | 'shellCommand' | 'powerShellCommand'>; onClose: () => void }) {
  const live = publication.status === 'published';
  return (
    <Dialog wide title={publication.title} onClose={onClose} actions={<Button variant="primary" onClick={onClose}>Done</Button>}>
      {live ? (
        <>
          <Command label="Link" command={publication.url} />
          {publication.shellCommand ? <Command label="Download everything (macOS, Linux)" command={publication.shellCommand} /> : null}
          {publication.powerShellCommand ? <Command label="Download everything (Windows)" command={publication.powerShellCommand} /> : null}
          <p className="muted">Take it down from Publications, with Unpublish.</p>
        </>
      ) : (
        <p>This publication is {publication.status}: it has no working link. Unpublish removes what is left of it.</p>
      )}
    </Dialog>
  );
}

export function PublishedDialog({ result, onClose }: { result: PublishResultDto; onClose: () => void }) {
  return (
    <Dialog wide title={`Published ${result.title}`} onClose={onClose} actions={<Button variant="primary" onClick={onClose}>Done</Button>}>
      <p>
        Revision {result.revision}, {plural(result.files, 'file')} ({formatBytes(result.bytes)}).
      </p>
      <Command label="Link" command={result.url} />
      <Command label="Download everything (macOS, Linux)" command={result.shellCommand} />
      <Command label="Download everything (Windows)" command={result.powerShellCommand} />
      {result.verified ? null : <p className="warning-text">Nobody could open it anonymously yet{result.verificationDetail ? ` (${result.verificationDetail})` : ''}. Check MYSYNC_PUBLISH_BASE_URL.</p>}
      <p className="muted">Take it down from Publications, with Unpublish.</p>
    </Dialog>
  );
}

export const NOTE_MAX = 16 * 1024;

export function AddNoteDialog({ share, onAdd, onClose }: { share: string; onAdd: (text: string) => Promise<ApiResult<unknown>>; onClose: () => void }) {
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string>();
  const submit = async () => {
    if (text.trim() === '') {
      setError('Type the note first, or press Esc.');
      return;
    }
    setBusy(true);
    const result = await onAdd(text);
    setBusy(false);
    if (result.ok) onClose();
    else setError(result.error.description);
  };
  return (
    <Dialog
      title={`Add a note to ${share}`}
      icon={notesIcon}
      onClose={onClose}
      actions={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant="primary" icon={addIcon} onClick={() => void submit()} busy={busy}>
            Add note
          </Button>
        </>
      }
    >
      <TextArea label="Note" value={text} onChange={(value) => { setText(value); setError(undefined); }} maxLength={NOTE_MAX} rows={6} error={error} hint="Everyone with the share sees it. Notes can't be edited, only deleted." />
    </Dialog>
  );
}

export function DeleteNoteDialog({ note, onDelete, onClose }: { note: NoteDto; onDelete: () => void; onClose: () => void }) {
  return (
    <Confirm title="Delete this note?" action="Delete note" destructive onConfirm={onDelete} onClose={onClose}>
      <p>
        “{firstLine(note.text)}” <span className="muted">by {note.author}</span>
      </p>
      <p>It goes for everyone with the share.</p>
    </Confirm>
  );
}

export function firstLine(text: string): string {
  const line = text.split('\n')[0] ?? '';
  return line.length > 120 ? `${line.slice(0, 119)}…` : line;
}

export function MassDeleteDialog({ here, files, fromShare, shared, onConfirm, onClose }: { here: number; files: number; fromShare: number; shared: number; onConfirm: () => void; onClose: () => void }) {
  const local = here >= fromShare;
  return (
    <Confirm
      title={local ? `This sync would delete ${here} of ${files} files here` : `This sync would remove ${fromShare} of ${shared} files from the share`}
      action={local ? `Delete ${plural(here, 'file')} and sync` : `Remove ${plural(fromShare, 'file')} and sync`}
      destructive
      onConfirm={onConfirm}
      onClose={onClose}
    >
      <p>
        {local
          ? 'The share no longer has them. That is more than half of this folder, so mysync stopped before changing anything.'
          : 'They are gone from this folder. That is more than half of the share, so mysync stopped before changing anything.'}
      </p>
    </Confirm>
  );
}

export function LargeUploadDialog({ files, bytes, onConfirm, onClose }: { files: number; bytes: number; onConfirm: () => void; onClose: () => void }) {
  return (
    <Confirm title="Upload this folder to the new share?" action="Upload and sync" onConfirm={onConfirm} onClose={onClose}>
      <p>
        This first sync uploads {plural(files, 'file')} ({formatBytes(bytes)}). Later syncs send only what changed.
      </p>
    </Confirm>
  );
}

export function QuitDialog({ running, onQuit, onClose }: { running: string | null; onQuit: () => void; onClose: () => void }) {
  return (
    <Dialog
      role="alertdialog"
      title="Quit mysync web?"
      icon={quitIcon}
      onClose={onClose}
      actions={
        <>
          <Button onClick={onClose}>Cancel</Button>
          <Button variant={running ? 'destructive' : 'primary'} icon={quitIcon} onClick={onQuit}>
            {running ? `Cancel the ${running} and quit` : 'Quit'}
          </Button>
        </>
      }
    >
      <p>{running ? `The ${running} is cancelled first; nothing half-done is committed.` : 'The page stops working; run mysync web again to come back.'}</p>
    </Dialog>
  );
}

export function UnpublishDialog({ publication, onConfirm, onClose }: { publication: PublicationDto; onConfirm: () => void; onClose: () => void }) {
  return (
    <Confirm title={`Take down ${publication.title}?`} action="Unpublish" destructive onConfirm={onConfirm} onClose={onClose}>
      <p>{publication.status === 'published' ? 'The link stops working at once, for everyone.' : 'This cleans up what is left of it.'}</p>
      <p className="muted">{publication.url}</p>
    </Confirm>
  );
}

const SCREEN_NAMES: Record<Screen, string> = { files: 'Files', conflicts: 'Conflicts', publications: 'Publications', notes: 'Notes', activity: 'Activity' };

/** Every key, from the same table the keyboard handler and the parity test use. */
export function HelpDialog({ onClose }: { onClose: () => void }) {
  const groups: (Screen | 'all')[] = ['all', 'files', 'conflicts', 'publications', 'notes'];
  return (
    <Dialog wide title="Keys" icon={terminalIcon} onClose={onClose} actions={<Button variant="primary" onClick={onClose}>Close</Button>}>
      <p className="muted">They work when no text field has focus, like mysync tui’s.</p>
      <div className="help-groups">
        {groups.map((group) => (
          <section key={group} aria-label={group === 'all' ? 'Everywhere' : SCREEN_NAMES[group]}>
            <h3>{group === 'all' ? 'Everywhere' : SCREEN_NAMES[group]}</h3>
            <dl className="help-keys">
              {KEYS.filter((binding) => (binding.screen ?? 'all') === group).map((binding) => (
                <div key={binding.action + binding.keys.join()}>
                  <dt>
                    {binding.keys.map((key) => (
                      <kbd key={key}>{keyLabel(key)}</kbd>
                    ))}
                  </dt>
                  <dd>{binding.label}</dd>
                </div>
              ))}
            </dl>
          </section>
        ))}
      </div>
    </Dialog>
  );
}

