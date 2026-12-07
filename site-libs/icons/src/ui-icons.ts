// Interface icons the command set doesn't cover (files, downloads, copying, searching, themes),
// drawn to the same construction: 24 × 24 grid, 20 × 20 live area, 1 px box corners, the folder
// tab a 45° step (the logo's folder), arrows as open chevrons with 2.5–3 px arms, and the part
// that acts marked `action`. Shapes are shared with the command icons where the meaning is
// shared: copy is clone's two boxes, download is push's tray turned around.

import type { IconDefinition } from './icon';

/** The logo's folder: a folder in a listing. */
export const folderIcon: IconDefinition = {
  name: 'folder',
  elements: [{ kind: 'path', d: 'M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z' }],
};

/** A file: a page with its corner turned down, like the note's. */
export const fileIcon: IconDefinition = {
  name: 'file',
  elements: [
    { kind: 'path', d: 'M14 3H6a1 1 0 0 0-1 1v16a1 1 0 0 0 1 1h12a1 1 0 0 0 1-1V8z' },
    { kind: 'path', d: 'M14 3v4a1 1 0 0 0 1 1h4' },
  ],
};

/** Download: push's tray, the arrow coming in. */
export const downloadIcon: IconDefinition = {
  name: 'download',
  elements: [
    { kind: 'path', d: 'M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3' },
    { kind: 'path', d: 'M12 4v11M8 11l4 4 4-4', action: true },
  ],
};

/** Copy: clone's two boxes, without its arrow. */
export const copyIcon: IconDefinition = {
  name: 'copy',
  elements: [
    { kind: 'path', d: 'M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3' },
    { kind: 'path', d: 'M9 8h10a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z' },
  ],
};

/** Done: the tick of resolve and self-check. */
export const checkIcon: IconDefinition = {
  name: 'check',
  elements: [{ kind: 'path', d: 'M5 12.5l4.5 4.5L19 7.5', action: true }],
};

export const searchIcon: IconDefinition = {
  name: 'search',
  elements: [
    { kind: 'circle', cx: 10.5, cy: 10.5, r: 6.5 },
    { kind: 'path', d: 'M15.5 15.5 20 20' },
  ],
};

/** A terminal: a box with a prompt chevron and the cursor. */
export const terminalIcon: IconDefinition = {
  name: 'terminal',
  elements: [
    { kind: 'path', d: 'M4 5h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M7 9.5l2.5 2.5L7 14.5', action: true },
    { kind: 'path', d: 'M12 14.5h5' },
  ],
};

/** Something is wrong: a warning sign. Pair it with the conflict colour. */
export const alertIcon: IconDefinition = {
  name: 'alert',
  elements: [
    { kind: 'path', d: 'M10.7 4.6a1.5 1.5 0 0 1 2.6 0l7.4 12.9a1.5 1.5 0 0 1-1.3 2.25H4.6a1.5 1.5 0 0 1-1.3-2.25z' },
    { kind: 'path', d: 'M12 9.5v4M12 16.75v.01', action: true },
  ],
  conflict: true,
};

export const sunIcon: IconDefinition = {
  name: 'sun',
  elements: [
    { kind: 'circle', cx: 12, cy: 12, r: 4 },
    { kind: 'path', d: 'M12 2.5v2M12 19.5v2M4.6 4.6 6 6M18 18l1.4 1.4M2.5 12h2M19.5 12h2M4.6 19.4 6 18M18 6l1.4-1.4' },
  ],
};

export const moonIcon: IconDefinition = {
  name: 'moon',
  elements: [{ kind: 'path', d: 'M20 14.5A8 8 0 0 1 9.5 4a8 8 0 1 0 10.5 10.5z' }],
};

/** Follow the system: a screen on its stand, the machine icon's box. */
export const monitorIcon: IconDefinition = {
  name: 'monitor',
  elements: [
    { kind: 'path', d: 'M5 4h14a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M9 20h6M12 16v4' },
  ],
};

/** Rescan: sync's turning arrow, once round. Looking again, not changing anything. */
export const rescanIcon: IconDefinition = {
  name: 'rescan',
  elements: [
    { kind: 'path', d: 'M20 12a8 8 0 1 1-2.4-5.7' },
    { kind: 'path', d: 'M18 3v4h-4', action: true },
  ],
};

/** Close: a dialog, a banner. */
export const closeIcon: IconDefinition = {
  name: 'close',
  elements: [{ kind: 'path', d: 'M6.5 6.5l11 11M17.5 6.5l-11 11' }],
};

/** Delete: a bin with its lid. Pair it with a confirmation. */
export const deleteIcon: IconDefinition = {
  name: 'delete',
  elements: [
    { kind: 'path', d: 'M4 7h16M9.5 7V4.5a.5.5 0 0 1 .5-.5h4a.5.5 0 0 1 .5.5V7' },
    { kind: 'path', d: 'M6 7l1 12a1 1 0 0 0 1 1h8a1 1 0 0 0 1-1l1-12' },
    { kind: 'path', d: 'M10 11v5M14 11v5', action: true },
  ],
};

/** Add: init's plus, on its own. */
export const addIcon: IconDefinition = {
  name: 'add',
  elements: [{ kind: 'path', d: 'M12 5v14M5 12h14', action: true }],
};

/** Up: push's arrow, without the tray. A change going to the share. */
export const arrowUpIcon: IconDefinition = {
  name: 'arrow-up',
  elements: [{ kind: 'path', d: 'M12 19V5M8 9l4-4 4 4', action: true }],
};

/** Down: download's arrow, without the tray. A change coming from the share. */
export const arrowDownIcon: IconDefinition = {
  name: 'arrow-down',
  elements: [{ kind: 'path', d: 'M12 5v14M8 15l4 4 4-4', action: true }],
};

/** Minus: something goes away (a delete in the list). */
export const minusIcon: IconDefinition = {
  name: 'minus',
  elements: [{ kind: 'path', d: 'M5 12h14', action: true }],
};

/** Quit: out of an open box, the arrow leaving. */
export const quitIcon: IconDefinition = {
  name: 'quit',
  elements: [
    { kind: 'path', d: 'M14 4H6a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h8' },
    { kind: 'path', d: 'M10 12h10M17 9l3 3-3 3', action: true },
  ],
};

/** Information: a circle with an i. The calm sibling of alert. */
export const infoIcon: IconDefinition = {
  name: 'info',
  elements: [
    { kind: 'circle', cx: 12, cy: 12, r: 8.5 },
    { kind: 'path', d: 'M12 11v5.5M12 7.75v.01', action: true },
  ],
};

/** Every interface icon (for galleries and tests). */
export const uiIcons: readonly IconDefinition[] = [
  folderIcon,
  fileIcon,
  downloadIcon,
  copyIcon,
  checkIcon,
  searchIcon,
  terminalIcon,
  alertIcon,
  sunIcon,
  moonIcon,
  monitorIcon,
  rescanIcon,
  closeIcon,
  deleteIcon,
  addIcon,
  arrowUpIcon,
  arrowDownIcon,
  minusIcon,
  quitIcon,
  infoIcon,
];
