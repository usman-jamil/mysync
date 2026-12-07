import { conflictIcon, diffIcon, Icon, resolveIcon } from '@mysync/site-icons';
import { EmptyState, formatBytes, formatDateTime, Panel } from '@mysync/site-ui';
import { Banner, Button } from '@mysync/site-ui/controls';
import { useEffect, useState } from 'react';
import type { Api } from '../api/client';
import type { ConflictDetailDto, ConflictSideDto, DiffDto, EntryDto, ErrorDto, StatusDto } from '../api/types';
import { age, plural } from '../lib/format';
import { type KeyRegistry, useScreenKeys } from './hooks';

export interface ConflictsProps {
  status: StatusDto;
  api: Pick<Api, 'diff'>;
  keys: KeyRegistry;
  busy: boolean;
  /** Opened from the file list: this one first. */
  focus: string | null;
  onResolve: (keep: 'local' | 'remote', paths: string[] | 'all') => void;
}

/** Every open conflict, both sides, Keep mine / Keep theirs (one or all), and the diff. */
export function Conflicts({ status, api, keys, busy, focus, onResolve }: ConflictsProps) {
  const conflicts = status.entries.filter((entry) => entry.status === 'conflict');
  const [selected, setSelected] = useState(() => Math.max(0, conflicts.findIndex((entry) => entry.path === focus)));
  const [diff, setDiff] = useState<{ path: string; result: DiffDto | ErrorDto | 'loading' } | null>(null);
  const current = conflicts[Math.min(selected, conflicts.length - 1)];
  const recorded = conflicts.filter((entry) => entry.recorded).map((entry) => entry.path);

  useEffect(() => {
    if (focus) {
      const index = conflicts.findIndex((entry) => entry.path === focus);
      if (index >= 0) setSelected(index);
    }
  }, [focus]); // eslint-disable-line react-hooks/exhaustive-deps

  const showDiff = (path: string) => {
    setDiff({ path, result: 'loading' });
    void api.diff(path).then((result) => setDiff({ path, result: result.ok ? result.value : result.error }));
  };

  const keep = (side: 'local' | 'remote', entry: EntryDto | undefined) => {
    if (entry?.recorded && !busy) onResolve(side, [entry.path]);
  };

  useScreenKeys(keys, {
    down: () => setSelected((i) => Math.min(conflicts.length - 1, i + 1)),
    up: () => setSelected((i) => Math.max(0, i - 1)),
    'keep-mine': () => keep('local', current),
    'keep-theirs': () => keep('remote', current),
    'all-mine': () => {
      if (recorded.length > 0 && !busy) onResolve('local', 'all');
    },
    'all-theirs': () => {
      if (recorded.length > 0 && !busy) onResolve('remote', 'all');
    },
    diff: () => {
      if (current) showDiff(current.path);
    },
    back: () => {
      if (!diff) return false;
      setDiff(null);
    },
  });

  if (conflicts.length === 0) {
    return <EmptyState>No conflicts. When both sides change the same file, it shows up here and nothing is overwritten.</EmptyState>;
  }

  return (
    <div className="conflicts">
      <div className="conflicts-bar">
        <p>
          {plural(conflicts.length, 'conflict')}. Both sides changed {conflicts.length === 1 ? 'this file' : 'these files'}; mysync left {conflicts.length === 1 ? 'it' : 'them'} as {conflicts.length === 1 ? 'it is' : 'they are'} on both sides.
        </p>
        <div className="actions">
          <Button icon={resolveIcon} onClick={() => onResolve('local', 'all')} disabled={busy || recorded.length === 0}>
            Keep mine for all
          </Button>
          <Button icon={resolveIcon} onClick={() => onResolve('remote', 'all')} disabled={busy || recorded.length === 0}>
            Keep theirs for all
          </Button>
        </div>
      </div>
      <ul className="conflict-list" aria-label="Conflicts">
        {conflicts.map((entry, index) => (
          <ConflictCard
            key={entry.path}
            entry={entry}
            detail={status.conflictDetails.find((detail) => detail.path === entry.path)}
            selected={index === selected}
            busy={busy}
            onSelect={() => setSelected(index)}
            onKeep={(side) => keep(side, entry)}
            onDiff={() => showDiff(entry.path)}
          />
        ))}
      </ul>
      {diff ? <DiffView path={diff.path} result={diff.result} onClose={() => setDiff(null)} /> : null}
    </div>
  );
}

function ConflictCard({ entry, detail, selected, busy, onSelect, onKeep, onDiff }: { entry: EntryDto; detail: ConflictDetailDto | undefined; selected: boolean; busy: boolean; onSelect: () => void; onKeep: (side: 'local' | 'remote') => void; onDiff: () => void }) {
  return (
    <li className={selected ? 'conflict-card selected' : 'conflict-card'} aria-current={selected || undefined} onClick={onSelect}>
      <h3>
        <Icon icon={conflictIcon} tone="duotone" size={18} />
        <span className="conflict-path">{entry.path}</span>
        <span className="muted conflict-kind">{entry.conflictKind ?? detail?.kind}</span>
      </h3>
      <div className="sides">
        <Side title="Yours, in this folder" side={detail?.local} who="this machine" tone="here" />
        <Side title="Theirs, in the share" side={detail?.remote} who={detail ? `${detail.remoteUpdatedBy} · revision ${detail.remoteRevision}` : (entry.changedBy ?? '')} tone="share" />
      </div>
      {entry.recorded ? (
        <p className="muted">Keep mine uploads your file. Keep theirs replaces your file with the share’s.</p>
      ) : (
        <p className="muted">Found by the rescan. Sync first (it leaves this file as it is), then decide it here.</p>
      )}
      <div className="actions">
        <Button small icon={diffIcon} onClick={onDiff}>
          Diff
        </Button>
        <Button small onClick={() => onKeep('local')} disabled={busy || !entry.recorded}>
          Keep mine
        </Button>
        <Button small onClick={() => onKeep('remote')} disabled={busy || !entry.recorded}>
          Keep theirs
        </Button>
      </div>
    </li>
  );
}

function Side({ title, side, who, tone }: { title: string; side: ConflictSideDto | null | undefined; who: string; tone: 'here' | 'share' }) {
  let what: string;
  if (side === undefined) what = '—';
  else if (side === null) what = 'deleted';
  else if (side.type === 'dir') what = 'a folder';
  else what = formatBytes(side.size ?? 0);
  return (
    <div className={`side ${tone}`}>
      <h4>{title}</h4>
      <p>{what}</p>
      {side?.mtimeUtc ? (
        <p className="muted">
          modified <time dateTime={side.mtimeUtc} title={formatDateTime(side.mtimeUtc)}>{age(side.mtimeUtc)}</time>
        </p>
      ) : null}
      <p className="muted">{who}</p>
    </div>
  );
}

/** The diff in the monospaced face, a `+`/`−` column as well as colour. */
export function DiffView({ path, result, onClose }: { path: string; result: DiffDto | ErrorDto | 'loading'; onClose: () => void }) {
  return (
    <Panel className="diff-view" labelledBy="diff-title">
      <div className="diff-head">
        <h2 id="diff-title">
          <Icon icon={diffIcon} tone="duotone" /> {path}
        </h2>
        <Button variant="quiet" small onClick={onClose}>
          Close
        </Button>
      </div>
      {result === 'loading' ? <p className="muted">Comparing…</p> : null}
      {result !== 'loading' && 'code' in result ? <Banner tone="error">{result.description}</Banner> : null}
      {result !== 'loading' && 'items' in result
        ? result.items.map((item) => (
            <div key={item.path} className="diff-item">
              {item.notes.map((note) => (
                <p key={note} className="muted">
                  {note}
                </p>
              ))}
              {item.sections.map((section) => (
                <section key={section.title} className="diff-section" aria-label={section.title}>
                  <h3>
                    {section.title}{' '}
                    <span className="muted">
                      {section.oldLabel} → {section.newLabel}
                      {section.outcome === 'text' ? ` · +${section.added} −${section.removed}` : ''}
                    </span>
                  </h3>
                  {section.outcome === 'text' ? <Hunks hunks={section.hunks} /> : <p className="muted">{outcomeText(section.outcome, section.description)}</p>}
                </section>
              ))}
            </div>
          ))
        : null}
    </Panel>
  );
}

function Hunks({ hunks }: { hunks: DiffDto['items'][number]['sections'][number]['hunks'] }) {
  return (
    <div className="diff-lines" role="table" aria-label="Changed lines">
      {hunks.map((hunk, h) => (
        <div key={h} role="rowgroup">
          <div className="diff-line hunk" role="row">
            <span role="cell" className="diff-op" />
            <span role="cell" className="diff-text">{hunk.header}</span>
          </div>
          {hunk.lines.map((line, i) => {
            const kind = line.op === '+' ? 'add' : line.op === '-' ? 'remove' : 'context';
            return (
              <div key={i} className={`diff-line ${kind}`} role="row">
                <span role="cell" className="diff-op" aria-label={kind === 'context' ? undefined : kind === 'add' ? 'added' : 'removed'}>
                  {kind === 'add' ? '+' : kind === 'remove' ? '−' : ' '}
                </span>
                <span role="cell" className="diff-text">{visible(line.text)}</span>
              </div>
            );
          })}
        </div>
      ))}
    </div>
  );
}

/** Control characters shown as symbols, as the TUI and `mysync diff` do: a file can't send escapes to the page. */
export function visible(text: string): string {
  let out = '';
  if (text.endsWith('\r')) text = text.slice(0, -1); // hidden on screen, as the TUI does
  for (const c of text) {
    const code = c.charCodeAt(0);
    if (code === 0x7f) out += '␡';
    else if (code < 0x20 && code !== 0x09 && code !== 0x0a) out += String.fromCharCode(0x2400 + code);
    else out += c;
  }
  return out;
}

function outcomeText(outcome: string, description: string | null): string {
  switch (outcome) {
    case 'identical':
      return 'The two versions are the same.';
    case 'binary':
      return 'Binary files: no line diff.';
    case 'too-large':
      return 'Too large to compare here (over 8 MiB or 200,000 lines).';
    case 'eol-only':
      return `Only the line endings differ${description ? ` (${description})` : ''}.`;
    case 'exec-only':
      return `Only the executable bit differs${description ? ` (${description})` : ''}.`;
    case 'type-mismatch':
      return description ?? 'A file on one side, a folder on the other.';
    default:
      return description ?? outcome;
  }
}
