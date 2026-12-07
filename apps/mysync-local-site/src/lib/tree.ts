// The folder's entries as a tree the list can show: one folder's children (folders first, with
// their rolled-up counts), or a search across the whole folder, either narrowed by a filter. Built
// once per status (100,000 entries in well under a second); every view after that is a lookup.

import type { EntryDto } from '../api/types';
import { type Filter, FILTERS, matchesFilter } from './status';

export type Counts = Record<Filter, number>;

export interface FolderRow {
  kind: 'folder';
  path: string;
  name: string;
  /** Entries below it, per filter (`all`: every entry). */
  counts: Counts;
  /** Bytes of the files below it, as the side that matters sizes them. */
  bytes: number;
  /** The share has something at or under it, or it's on disk: what Push and Download need. */
  entry: EntryDto | null;
  onDisk: boolean;
}

export interface FileRow {
  kind: 'file';
  path: string;
  name: string;
  entry: EntryDto;
}

export type Row = FolderRow | FileRow;

const zero = (): Counts => ({ all: 0, here: 0, share: 0, conflicts: 0, other: 0, synced: 0 });

function nameOf(path: string): string {
  const slash = path.lastIndexOf('/');
  return slash < 0 ? path : path.slice(slash + 1);
}

export function parentOf(path: string): string {
  const slash = path.lastIndexOf('/');
  return slash < 0 ? '' : path.slice(0, slash);
}

const ordinal = (a: string, b: string) => (a < b ? -1 : a > b ? 1 : 0);

function byKindThenName(a: Row, b: Row): number {
  if (a.kind !== b.kind) return a.kind === 'folder' ? -1 : 1;
  return ordinal(a.name, b.name);
}

export class FolderTree {
  private readonly folders = new Map<string, FolderRow>();
  private readonly children = new Map<string, Row[]>();
  private readonly all: Row[] = [];
  readonly counts: Counts = zero();

  constructor(entries: readonly EntryDto[]) {
    this.folders.set('', { kind: 'folder', path: '', name: '', counts: zero(), bytes: 0, entry: null, onDisk: true });
    for (const entry of entries) {
      if (entry.isFolder) {
        const folder = this.folder(entry.path);
        folder.entry = entry;
        folder.onDisk = folder.onDisk || entry.onDisk;
        this.count(entry, parentOf(entry.path), true);
        continue;
      }
      const row: FileRow = { kind: 'file', path: entry.path, name: nameOf(entry.path), entry };
      this.childrenOf(parentOf(entry.path)).push(row);
      this.all.push(row);
      this.count(entry, parentOf(entry.path), false);
    }
    for (const list of this.children.values()) list.sort(byKindThenName);
    this.all.sort((a, b) => ordinal(a.path, b.path));
  }

  /** Is there such a folder? */
  has(path: string): boolean {
    return this.folders.has(path);
  }

  /** The entry at a path, if the status has one. */
  find(path: string): Row | undefined {
    return this.folders.get(path) ?? this.all.find((row) => row.path === path);
  }

  /** One folder's children: folders first, then files, by name; with a filter, only what it keeps. */
  rows(folder: string, filter: Filter = 'all'): Row[] {
    const list = this.children.get(folder) ?? [];
    return filter === 'all' ? list : list.filter((row) => (row.kind === 'folder' ? row.counts[filter] > 0 || (row.entry !== null && matchesFilter(row.entry.status, filter)) : matchesFilter(row.entry.status, filter)));
  }

  /** Every file and folder whose path contains the text (any case), in path order. */
  search(text: string, filter: Filter = 'all'): Row[] {
    const needle = text.toLowerCase();
    return this.all.filter((row) => {
      if (!row.path.toLowerCase().includes(needle)) return false;
      if (row.kind === 'file') return matchesFilter(row.entry.status, filter);
      return filter === 'all' || row.counts[filter] > 0 || (row.entry !== null && matchesFilter(row.entry.status, filter));
    });
  }

  private childrenOf(folder: string): Row[] {
    let list = this.children.get(folder);
    if (!list) {
      list = [];
      this.children.set(folder, list);
    }
    return list;
  }

  private folder(path: string): FolderRow {
    const known = this.folders.get(path);
    if (known) return known;
    const row: FolderRow = { kind: 'folder', path, name: nameOf(path), counts: zero(), bytes: 0, entry: null, onDisk: false };
    this.folders.set(path, row);
    this.childrenOf(parentOf(path)).push(row);
    this.all.push(row);
    if (path !== '') this.folder(parentOf(path));
    return row;
  }

  /** Counts the entry for the whole folder and every folder above it. */
  private count(entry: EntryDto, folder: string, isFolder: boolean) {
    for (const filter of FILTERS) {
      if (matchesFilter(entry.status, filter.value)) this.counts[filter.value] += 1;
    }
    let path: string | null = folder;
    while (path !== null) {
      const row = this.folder(path);
      for (const filter of FILTERS) {
        if (matchesFilter(entry.status, filter.value)) row.counts[filter.value] += 1;
      }
      if (!isFolder) row.bytes += entry.size ?? 0;
      if (entry.onDisk) row.onDisk = true;
      path = path === '' ? null : parentOf(path);
    }
  }
}
