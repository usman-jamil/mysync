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
];
