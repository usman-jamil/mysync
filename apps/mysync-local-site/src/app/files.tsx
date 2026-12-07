import { conflictIcon, downloadIcon, fileIcon, folderIcon, Icon, pushIcon } from '@mysync/site-icons';
import { Breadcrumbs, FileTable, formatBytes, formatDateTime, Panel, SearchBox } from '@mysync/site-ui';
import { FilterChips, StatusBadge } from '@mysync/site-ui/controls';
import { useEffect, useMemo, useRef, useState } from 'react';
import { downloadUrl } from '../api/client';
import type { StatusDto } from '../api/types';
import { age, plural } from '../lib/format';
import { folderHash } from '../lib/paths';
import { details, type Filter, FILTERS, STATUS } from '../lib/status';
import { type FolderRow, FolderTree, parentOf, type Row } from '../lib/tree';
import { type KeyRegistry, useDebounced, useHashFolder, useScreenKeys } from './hooks';

const ROW_HEIGHT = 52;

export interface FilesProps {
  status: StatusDto;
  keys: KeyRegistry;
  /** Push is refused while the last rescan failed (Download reads the share afresh, so it stays). */
  blocked: boolean;
  onPush: (path: string) => void;
  onShowConflict: (path: string) => void;
}

/** The summary and the folder's files: filters, search, breadcrumbs and the list. */
export function Files({ status, keys, blocked, onPush, onShowConflict }: FilesProps) {
  const tree = useMemo(() => new FolderTree(status.entries), [status.entries]);
  const hashFolder = useHashFolder();
  const folder = tree.has(hashFolder) ? hashFolder : '';
  const [filter, setFilter] = useState<Filter>('all');
  const [query, setQuery] = useState('');
  const search = useDebounced(query, 150).trim();
  const [selected, setSelected] = useState(-1);
  const searchRef = useRef<HTMLInputElement>(null);

  const rows = useMemo(() => (search === '' ? tree.rows(folder, filter) : tree.search(search, filter)), [tree, folder, filter, search]);
  useEffect(() => setSelected(-1), [folder, filter, search]);

  const current: Row | undefined = rows[selected];
  const filterIndex = FILTERS.findIndex((f) => f.value === filter);

  useScreenKeys(keys, {
    down: () => setSelected((i) => Math.min(rows.length - 1, i + 1)),
    up: () => setSelected((i) => Math.max(0, i - 1)),
    open: () => {
      if (current?.kind === 'folder') window.location.hash = folderHash(current.path);
      else return false;
    },
    parent: () => {
      if (folder === '' || search !== '') return false;
      window.location.hash = folderHash(parentOf(folder));
    },
    get: () => {
      if (current?.kind === 'file' && current.entry.inShare) window.location.assign(downloadUrl(current.path));
    },
    push: () => {
      if (current && canPush(current) && !blocked) onPush(current.path);
    },
    'filter-next': () => setFilter(FILTERS[(filterIndex + 1) % FILTERS.length].value),
    'filter-previous': () => setFilter(FILTERS[(filterIndex - 1 + FILTERS.length) % FILTERS.length].value),
    'filter-1': () => setFilter('all'),
    'filter-2': () => setFilter('here'),
    'filter-3': () => setFilter('share'),
    'filter-4': () => setFilter('conflicts'),
    'filter-5': () => setFilter('other'),
    'filter-6': () => setFilter('synced'),
    search: () => searchRef.current?.focus(),
    back: () => {
      if (query === '' && filter === 'all') return false;
      setQuery('');
      setFilter('all');
    },
  });

  return (
    <>
      <Summary status={status} />
      <div className="toolbar">
        {search === '' ? (
          <Breadcrumbs folder={folder} rootLabel={rootName(status.rootPath)} href={folderHash} />
        ) : (
          <p className="search-summary" role="status">
            {plural(rows.length, 'match', 'matches')} for “{search}”
          </p>
        )}
        <SearchBox
          value={query}
          onChange={setQuery}
          label="Search this folder"
          inputRef={searchRef}
          onKeyDown={(event) => {
            if (event.key === 'Escape') {
              setQuery('');
              event.currentTarget.blur();
              event.stopPropagation();
            } else if (event.key === 'Enter') event.currentTarget.blur();
          }}
        />
      </div>
      <FilterChips label="Show" value={filter} onChange={setFilter} chips={FILTERS.map((f) => ({ ...f, count: tree.counts[f.value] }))} />
      <FileTable
        key={search === '' ? `folder:${folder}` : 'search'}
        rows={rows}
        rowKey={(row) => row.kind + row.path}
        rowHeight={ROW_HEIGHT}
        label="Files"
        scrollToIndex={selected >= 0 ? selected : undefined}
        rowClassName={(_row, index) => (index === selected ? 'selected' : undefined)}
        emptyText={search !== '' || filter !== 'all' ? 'Nothing matches.' : 'This folder is empty.'}
        header={
          <>
            <span role="columnheader" className="col-name">Name</span>
            <span role="columnheader" className="col-status">Status</span>
            <span role="columnheader" className="col-size">Size</span>
            <span role="columnheader" className="col-details">Details</span>
            <span role="columnheader" className="col-actions"><span className="visually-hidden">Actions</span></span>
          </>
        }
        renderRow={(row) =>
          row.kind === 'folder' ? (
            <FolderCells row={row} showFolder={search !== ''} blocked={blocked} onPush={onPush} />
          ) : (
            <FileCells row={row} showFolder={search !== ''} blocked={blocked} onPush={onPush} onShowConflict={onShowConflict} />
          )
        }
      />
    </>
  );
}

function rootName(path: string): string {
  const parts = path.split(/[\\/]/).filter(Boolean);
  return parts[parts.length - 1] ?? path;
}

function canPush(row: Row): boolean {
  return row.kind === 'folder' ? row.onDisk && row.path !== '' : row.entry.onDisk;
}

/** What sync would do, in the TUI's words. */
export function Summary({ status }: { status: StatusDto }) {
  const parts: { key: string; text: string; tone: string }[] = [];
  if (status.toUpload.files > 0) parts.push({ key: 'up', text: `↑ ${plural(status.toUpload.files, 'file')} to upload (${formatBytes(status.toUpload.bytes)})`, tone: 'here' });
  if (status.toDownload.files > 0) parts.push({ key: 'down', text: `↓ ${plural(status.toDownload.files, 'file')} to download (${formatBytes(status.toDownload.bytes)})`, tone: 'share' });
  if (status.toDelete > 0) parts.push({ key: 'delete', text: `− ${plural(status.toDelete, 'file')} to delete`, tone: 'quiet' });
  if (status.conflicts > 0) parts.push({ key: 'conflicts', text: `! ${plural(status.conflicts, 'conflict')}`, tone: 'conflict' });
  if (status.skipped > 0) parts.push({ key: 'skipped', text: `${status.skipped.toLocaleString()} skipped`, tone: 'quiet' });

  let headline: string;
  if (status.shareEntryCount === 0 && status.toUpload.files === 0) headline = 'This share is new and empty.';
  else if (status.shareEntryCount === 0) headline = `${plural(status.toUpload.files, 'file')} here aren’t in the share yet. Sync uploads them.`;
  else if (status.pendingChanges === 0 && status.conflicts === 0) headline = 'Everything is in sync.';
  else headline = `${plural(status.pendingChanges, 'change')} to sync.`;

  return (
    <Panel className="summary" labelledBy="summary-title">
      <h2 id="summary-title">{headline}</h2>
      {parts.length === 0 ? null : (
        <ul className="summary-parts">
          {parts.map((part) => (
            <li key={part.key} className={`summary-part ${part.tone}`}>
              {part.text}
            </li>
          ))}
        </ul>
      )}
      {status.warnings.length === 0 ? null : (
        <ul className="summary-warnings">
          {status.warnings.map((warning) => (
            <li key={warning}>{warning}</li>
          ))}
        </ul>
      )}
    </Panel>
  );
}

function Location({ path, show }: { path: string; show: boolean }) {
  if (!show) return null;
  const folder = parentOf(path);
  return <span className="row-location">{folder === '' ? '/' : folder}</span>;
}

function rollup(row: FolderRow): { tone: 'here' | 'share' | 'conflict' | 'quiet'; text: string; details: string } {
  const { counts } = row;
  const changes = [
    counts.conflicts > 0 ? plural(counts.conflicts, 'conflict') : null,
    counts.here > 0 ? `${counts.here.toLocaleString()} here` : null,
    counts.share > 0 ? `${counts.share.toLocaleString()} in share` : null,
    counts.other > 0 ? `${counts.other.toLocaleString()} skipped` : null,
  ].filter((part): part is string => part !== null);
  let detail = changes.join(' · ');
  if (changes.length === 0) detail = counts.all === 0 ? 'Empty' : plural(counts.all, 'item');
  if (counts.conflicts > 0) return { tone: 'conflict', text: plural(counts.conflicts, 'conflict'), details: detail };
  if (counts.here > 0) return { tone: 'here', text: `${counts.here.toLocaleString()} to upload`, details: detail };
  if (counts.share > 0) return { tone: 'share', text: `${counts.share.toLocaleString()} to download`, details: detail };
  return { tone: 'quiet', text: counts.all === counts.synced ? 'in sync' : 'no changes', details: detail };
}

const ROLLUP_ICONS = { conflict: conflictIcon, here: STATUS['new-here'].icon, share: STATUS['new-in-share'].icon, quiet: STATUS.synced.icon } as const;

function FolderCells({ row, showFolder, blocked, onPush }: { row: FolderRow; showFolder: boolean; blocked: boolean; onPush: (path: string) => void }) {
  const look = rollup(row);
  const icon = ROLLUP_ICONS[look.tone];
  return (
    <>
      <span role="cell" className="col-name">
        <Icon icon={folderIcon} className="row-icon folder" />
        <span className="row-text">
          <a className="row-name" href={folderHash(row.path)}>
            {row.name}
          </a>
          <Location path={row.path} show={showFolder} />
          <span className="row-meta-mobile">{look.details}</span>
        </span>
      </span>
      <span role="cell" className="col-status">
        <StatusBadge tone={look.tone} icon={icon}>
          {look.text}
        </StatusBadge>
      </span>
      <span role="cell" className="col-size">{row.bytes > 0 ? formatBytes(row.bytes) : '—'}</span>
      <span role="cell" className="col-details muted">{look.details}</span>
      <span role="cell" className="col-actions">
        {row.onDisk ? (
          <button type="button" className="icon-button small" disabled={blocked} onClick={() => onPush(row.path)} aria-label={`Push ${row.name} to another share`} title="Push to another share">
            <Icon icon={pushIcon} tone="duotone" size={16} />
          </button>
        ) : null}
      </span>
    </>
  );
}

function FileCells({ row, showFolder, blocked, onPush, onShowConflict }: { row: Extract<Row, { kind: 'file' }>; showFolder: boolean; blocked: boolean; onPush: (path: string) => void; onShowConflict: (path: string) => void }) {
  const { entry } = row;
  const look = STATUS[entry.status];
  const detail = details(entry, (iso) => `modified ${age(iso)}`);
  return (
    <>
      <span role="cell" className="col-name">
        <Icon icon={fileIcon} className="row-icon" />
        <span className="row-text">
          <span className="row-name" title={row.path}>
            {row.name}
          </span>
          <Location path={row.path} show={showFolder} />
          <span className="row-meta-mobile">
            {look.word}
            {entry.size === null ? '' : ` · ${formatBytes(entry.size)}`}
          </span>
        </span>
      </span>
      <span role="cell" className="col-status">
        <StatusBadge tone={look.tone} icon={look.icon}>
          {look.word}
        </StatusBadge>
      </span>
      <span role="cell" className="col-size">{entry.size === null ? '—' : formatBytes(entry.size)}</span>
      <span role="cell" className="col-details muted" title={entry.mtimeUtc ? formatDateTime(entry.mtimeUtc) : undefined}>
        {detail}
      </span>
      <span role="cell" className="col-actions">
        {entry.status === 'conflict' ? (
          <button type="button" className="icon-button small" onClick={() => onShowConflict(entry.path)} aria-label={`Show the conflict in ${row.name}`} title="Show the conflict">
            <Icon icon={conflictIcon} tone="duotone" size={16} />
          </button>
        ) : null}
        {entry.onDisk ? (
          <button type="button" className="icon-button small" disabled={blocked} onClick={() => onPush(entry.path)} aria-label={`Push ${row.name} to another share`} title="Push to another share">
            <Icon icon={pushIcon} tone="duotone" size={16} />
          </button>
        ) : null}
        {entry.inShare ? (
          <a className="icon-button small" href={downloadUrl(entry.path)} aria-label={`Download the share’s version of ${row.name}`} title="Download the share’s version">
            <Icon icon={downloadIcon} tone="duotone" size={16} />
          </a>
        ) : null}
      </span>
    </>
  );
}
