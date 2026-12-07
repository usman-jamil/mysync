// The page's keys: one table drives the keyboard handler, the help list (?) and the parity test
// (keys.spec.ts), which checks it against mysync tui's TuiParity table so the page reaches every
// session capability the TUI does. Keys work when no field has focus, like mysync tui's.

export type Screen = 'files' | 'conflicts' | 'publications' | 'notes' | 'activity';

export type KeyAction =
  | 'rescan'
  | 'sync'
  | 'push'
  | 'get'
  | 'open'
  | 'parent'
  | 'up'
  | 'down'
  | 'filter-next'
  | 'filter-previous'
  | 'filter-1'
  | 'filter-2'
  | 'filter-3'
  | 'filter-4'
  | 'filter-5'
  | 'filter-6'
  | 'search'
  | 'conflicts'
  | 'publications'
  | 'notes'
  | 'activity'
  | 'help'
  | 'back'
  | 'keep-mine'
  | 'keep-theirs'
  | 'all-mine'
  | 'all-theirs'
  | 'diff'
  | 'publish'
  | 'unpublish'
  | 'reload'
  | 'add-note'
  | 'delete-note';

export interface KeyBinding {
  /** `KeyboardEvent.key` values (case matters: `P` is Shift+P). */
  keys: readonly string[];
  /** As the help list shows it. */
  label: string;
  action: KeyAction;
  /** Where it works; every screen when absent. A screen's own binding wins over a global one. */
  screen?: Screen;
  /** The IFolderSession member it reaches (TuiParity's names), for the parity test. */
  session?: string;
}

export const KEYS: readonly KeyBinding[] = [
  { keys: ['r'], label: 'Rescan', action: 'rescan', session: 'Rescan' },
  { keys: ['s'], label: 'Sync', action: 'sync', session: 'Sync' },
  { keys: ['c'], label: 'Conflicts', action: 'conflicts' },
  { keys: ['P'], label: 'Publications', action: 'publications', session: 'ListPublicationsAsync' },
  { keys: ['n'], label: 'Notes', action: 'notes', session: 'ListNotesAsync' },
  { keys: ['l'], label: 'Activity', action: 'activity' },
  { keys: ['/'], label: 'Search', action: 'search' },
  { keys: ['?'], label: 'Keys', action: 'help' },
  { keys: ['Escape'], label: 'Back, or cancel the job', action: 'back', session: 'Cancel' },

  { keys: ['ArrowDown', 'j'], label: 'Next row', action: 'down', screen: 'files' },
  { keys: ['ArrowUp', 'k'], label: 'Previous row', action: 'up', screen: 'files' },
  { keys: ['Enter', 'ArrowRight'], label: 'Open the folder', action: 'open', screen: 'files' },
  { keys: ['Backspace', 'ArrowLeft'], label: 'Up one folder', action: 'parent', screen: 'files' },
  { keys: ['g'], label: 'Download the share’s version', action: 'get', screen: 'files', session: 'OpenShareFileAsync' },
  { keys: ['p'], label: 'Push to another share', action: 'push', screen: 'files', session: 'Push' },
  { keys: ['f'], label: 'Next filter', action: 'filter-next', screen: 'files' },
  { keys: ['F'], label: 'Previous filter', action: 'filter-previous', screen: 'files' },
  { keys: ['1'], label: 'Show all', action: 'filter-1', screen: 'files' },
  { keys: ['2'], label: 'Show changes here', action: 'filter-2', screen: 'files' },
  { keys: ['3'], label: 'Show changes in the share', action: 'filter-3', screen: 'files' },
  { keys: ['4'], label: 'Show conflicts', action: 'filter-4', screen: 'files' },
  { keys: ['5'], label: 'Show skipped and ignored', action: 'filter-5', screen: 'files' },
  { keys: ['6'], label: 'Show synced', action: 'filter-6', screen: 'files' },

  { keys: ['ArrowDown', 'j'], label: 'Next conflict', action: 'down', screen: 'conflicts' },
  { keys: ['ArrowUp', 'k'], label: 'Previous conflict', action: 'up', screen: 'conflicts' },
  { keys: ['m'], label: 'Keep mine', action: 'keep-mine', screen: 'conflicts', session: 'Resolve' },
  { keys: ['t'], label: 'Keep theirs', action: 'keep-theirs', screen: 'conflicts', session: 'Resolve' },
  { keys: ['M'], label: 'Keep mine for all', action: 'all-mine', screen: 'conflicts', session: 'Resolve' },
  { keys: ['T'], label: 'Keep theirs for all', action: 'all-theirs', screen: 'conflicts', session: 'Resolve' },
  { keys: ['d'], label: 'Diff', action: 'diff', screen: 'conflicts', session: 'DiffAsync' },

  { keys: ['ArrowDown', 'j'], label: 'Next publication', action: 'down', screen: 'publications' },
  { keys: ['ArrowUp', 'k'], label: 'Previous publication', action: 'up', screen: 'publications' },
  { keys: ['n'], label: 'Publish', action: 'publish', screen: 'publications', session: 'Publish' },
  { keys: ['u'], label: 'Unpublish', action: 'unpublish', screen: 'publications', session: 'Unpublish' },
  { keys: ['Enter'], label: 'Link and download commands', action: 'open', screen: 'publications' },
  { keys: ['r'], label: 'Reload', action: 'reload', screen: 'publications', session: 'ListPublicationsAsync' },

  { keys: ['ArrowDown', 'j'], label: 'Next note', action: 'down', screen: 'notes' },
  { keys: ['ArrowUp', 'k'], label: 'Previous note', action: 'up', screen: 'notes' },
  { keys: ['a'], label: 'Add a note', action: 'add-note', screen: 'notes', session: 'AddNoteAsync' },
  { keys: ['d'], label: 'Delete the note', action: 'delete-note', screen: 'notes', session: 'DeleteNoteAsync' },
  { keys: ['r'], label: 'Reload', action: 'reload', screen: 'notes', session: 'ListNotesAsync' },
];

/**
 * How the page reaches each IFolderSession member that has no key: the parity test requires every
 * member of TuiParity to be here or in KEYS.
 */
export const WITHOUT_KEYS: Readonly<Record<string, string>> = {
  Status: 'the file list and the summary (GET /api/state, then the event stream)',
  Running: 'the header and the progress view',
  TryReadEvent: 'the event stream (GET /api/events)',
  WaitForEventAsync: 'the event stream (GET /api/events)',
  SaveShareFileAsync: 'g downloads through the browser instead: the browser saves the file',
  WhenIdleAsync: 'Quit during a job (the server waits for the cancelled job)',
};

/** The binding for a key on a screen: the screen's own first, then a global one. */
export function bindingFor(key: string, screen: Screen): KeyBinding | undefined {
  return KEYS.find((binding) => binding.screen === screen && binding.keys.includes(key)) ?? KEYS.find((binding) => binding.screen === undefined && binding.keys.includes(key));
}

/** How a key is written in the help list. */
export function keyLabel(key: string): string {
  switch (key) {
    case 'ArrowDown':
      return '↓';
    case 'ArrowUp':
      return '↑';
    case 'ArrowRight':
      return '→';
    case 'ArrowLeft':
      return '←';
    case 'Escape':
      return 'Esc';
    case 'Backspace':
      return '⌫';
    default:
      return key;
  }
}
