import type { EntryDto } from '../api/types';
import { entry, everyStatus } from '../testing/server';
import { FILTERS, matchesFilter, STATUS } from './status';
import { FolderTree, parentOf } from './tree';

describe('the folder tree', () => {
  const tree = new FolderTree(everyStatus());

  it('lists folders first, then files, by name', () => {
    expect(tree.rows('', 'all').map((row) => row.name)).toEqual([
      'docs',
      'changed-here.txt',
      'changed-in-share.txt',
      'conflict.txt',
      'deleted-here.txt',
      'deleted-in-share.txt',
      'ignored.log',
      'new-here.txt',
      'new-in-share.txt',
      'skipped.txt',
      'synced.txt',
    ]);
    expect(tree.rows('docs', 'all').map((row) => row.path)).toEqual(['docs/guide.md', 'docs/new.md']);
  });

  it('counts every filter for the whole folder and rolls them up per folder', () => {
    expect(tree.counts).toEqual({ all: 13, here: 4, share: 3, conflicts: 1, other: 2, synced: 3 });
    const docs = tree.rows('', 'all')[0];
    expect(docs.kind).toBe('folder');
    if (docs.kind === 'folder') {
      expect(docs.counts).toMatchObject({ all: 2, here: 1, synced: 1 });
      expect(docs.onDisk).toBe(true);
    }
  });

  it('narrows by filter, keeping folders that hold a match', () => {
    expect(tree.rows('', 'here').map((row) => row.name)).toEqual(['docs', 'changed-here.txt', 'deleted-here.txt', 'new-here.txt']);
    expect(tree.rows('', 'conflicts').map((row) => row.name)).toEqual(['conflict.txt']);
  });

  it('searches the whole folder, ignoring case', () => {
    expect(tree.search('NEW', 'all').map((row) => row.path)).toEqual(expect.arrayContaining(['docs/new.md', 'new-here.txt', 'new-in-share.txt']));
    expect(tree.search('new', 'share').map((row) => row.path)).toEqual(['new-in-share.txt']);
  });

  it('builds 100,000 entries quickly', () => {
    const many: EntryDto[] = Array.from({ length: 100_000 }, (_, i) => entry(`folder-${String(i % 100).padStart(3, '0')}/file-${i}.log`, i % 7 === 0 ? 'changed-here' : 'synced'));
    const started = performance.now();
    const big = new FolderTree(many);
    big.rows('folder-001', 'all');
    big.search('file-99', 'all');
    expect(performance.now() - started).toBeLessThan(3000);
    expect(big.rows('', 'all')).toHaveLength(100);
  });

  it('knows a path’s parent', () => {
    expect(parentOf('a/b/c')).toBe('a/b');
    expect(parentOf('a')).toBe('');
  });
});

describe('the statuses', () => {
  it('give each one an icon and a word', () => {
    for (const look of Object.values(STATUS)) {
      expect(look.word).not.toBe('');
      expect(look.icon).toBeDefined();
    }
  });

  it('put each status under exactly one filter besides All', () => {
    for (const status of Object.keys(STATUS) as (keyof typeof STATUS)[]) {
      expect(FILTERS.filter((filter) => filter.value !== 'all' && matchesFilter(status, filter.value))).toHaveLength(1);
    }
  });
});
