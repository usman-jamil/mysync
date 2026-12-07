import { arrowDownIcon, arrowUpIcon, checkIcon, conflictIcon, type IconDefinition, infoIcon, minusIcon } from '@mysync/site-icons';
import type { StatusTone } from '@mysync/site-ui/controls';
import type { EntryDto, FileStatus } from '../api/types';

export interface StatusLook {
  /** The word, as `mysync tui` writes it. */
  word: string;
  tone: StatusTone;
  icon: IconDefinition;
}

/** Every status has an icon and a word (never colour alone), on the tint of its side. */
export const STATUS: Record<FileStatus, StatusLook> = {
  'new-here': { word: 'new here', tone: 'here', icon: arrowUpIcon },
  'changed-here': { word: 'changed here', tone: 'here', icon: arrowUpIcon },
  'deleted-here': { word: 'deleted here', tone: 'here', icon: minusIcon },
  'new-in-share': { word: 'new in share', tone: 'share', icon: arrowDownIcon },
  'changed-in-share': { word: 'changed in share', tone: 'share', icon: arrowDownIcon },
  'deleted-in-share': { word: 'deleted in share', tone: 'share', icon: minusIcon },
  conflict: { word: 'conflict', tone: 'conflict', icon: conflictIcon },
  synced: { word: 'in sync', tone: 'quiet', icon: checkIcon },
  ignored: { word: 'ignored', tone: 'quiet', icon: infoIcon },
  skipped: { word: 'skipped', tone: 'quiet', icon: infoIcon },
};

/** The six filters of `mysync tui`, in its order. */
export type Filter = 'all' | 'here' | 'share' | 'conflicts' | 'other' | 'synced';

export const FILTERS: readonly { value: Filter; label: string }[] = [
  { value: 'all', label: 'All' },
  { value: 'here', label: 'Here' },
  { value: 'share', label: 'Share' },
  { value: 'conflicts', label: 'Conflicts' },
  { value: 'other', label: 'Other' },
  { value: 'synced', label: 'Synced' },
];

export function matchesFilter(status: FileStatus, filter: Filter): boolean {
  switch (filter) {
    case 'all':
      return true;
    case 'here':
      return status === 'new-here' || status === 'changed-here' || status === 'deleted-here';
    case 'share':
      return status === 'new-in-share' || status === 'changed-in-share' || status === 'deleted-in-share';
    case 'conflicts':
      return status === 'conflict';
    case 'other':
      return status === 'skipped' || status === 'ignored';
    case 'synced':
      return status === 'synced';
  }
}

/** The Details column, as `mysync tui` fills it. `when` formats a time. */
export function details(entry: EntryDto, when: (iso: string) => string): string {
  switch (entry.status) {
    case 'new-here':
    case 'changed-here':
      return entry.mtimeUtc ? when(entry.mtimeUtc) : '';
    case 'new-in-share':
    case 'changed-in-share':
      return [entry.changedBy, entry.changedAt === null ? null : `rev ${entry.changedAt}`].filter(Boolean).join(' · ');
    case 'conflict':
      return 'both sides changed it';
    case 'deleted-here':
      return 'will leave the share';
    case 'deleted-in-share':
      return 'will be deleted here';
    case 'skipped':
    case 'ignored':
      return entry.detail ?? '';
    case 'synced':
      return '';
  }
}
