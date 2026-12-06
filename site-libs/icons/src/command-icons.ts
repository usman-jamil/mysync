// The command icons, from assets/icons/*.svg (the delivered set, the source of truth): one per
// mysync command, in the order of the iconography sheet. command-icons.spec.ts checks every
// definition against its two SVG files, so change the SVG and this file together.

import type { CommandIconDefinition } from './icon';

/** New share: `mysync init`. */
export const initIcon: CommandIconDefinition = {
  name: 'init',
  label: 'New share',
  command: 'mysync init',
  elements: [
    { kind: 'path', d: 'M3 6.5A1.5 1.5 0 0 1 4.5 5H9l2 2h8.5A1.5 1.5 0 0 1 21 8.5v9a1.5 1.5 0 0 1-1.5 1.5h-15A1.5 1.5 0 0 1 3 17.5z' },
    { kind: 'path', d: 'M12 10.5v5M9.5 13h5', action: true },
  ],
};

/** Sync: `mysync sync`. */
export const syncIcon: CommandIconDefinition = {
  name: 'sync',
  label: 'Sync',
  command: 'mysync sync',
  elements: [
    { kind: 'path', d: 'M19.5 10A8 8 0 0 0 5.6 7.2L4 9' },
    { kind: 'path', d: 'M4 4.5V9h4.5', action: true },
    { kind: 'path', d: 'M4.5 14a8 8 0 0 0 13.9 2.8L20 15' },
    { kind: 'path', d: 'M20 19.5V15h-4.5', action: true },
  ],
};

/** Clone: `mysync clone`. */
export const cloneIcon: CommandIconDefinition = {
  name: 'clone',
  label: 'Clone',
  command: 'mysync clone',
  elements: [
    { kind: 'path', d: 'M16 8V5a1 1 0 0 0-1-1H5a1 1 0 0 0-1 1v10a1 1 0 0 0 1 1h3' },
    { kind: 'path', d: 'M9 8h10a1 1 0 0 1 1 1v10a1 1 0 0 1-1 1H9a1 1 0 0 1-1-1V9a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M14 11v6M11.5 14.5 14 17l2.5-2.5', action: true },
  ],
};

/** Push from server: `mysync push`. */
export const pushIcon: CommandIconDefinition = {
  name: 'push',
  label: 'Push from server',
  command: 'mysync push',
  elements: [
    { kind: 'path', d: 'M4 15v3a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-3' },
    { kind: 'path', d: 'M12 15V4M8 8l4-4 4 4', action: true },
  ],
};

/** Container / bucket: `mysync info`. */
export const storageIcon: CommandIconDefinition = {
  name: 'storage',
  label: 'Container / bucket',
  command: 'mysync info',
  elements: [
    { kind: 'ellipse', cx: 12, cy: 6, rx: 7, ry: 2.5 },
    { kind: 'path', d: 'M5 6v12c0 1.4 3.1 2.5 7 2.5s7-1.1 7-2.5V6' },
    { kind: 'path', d: 'M5 12c0 1.4 3.1 2.5 7 2.5s7-1.1 7-2.5', action: true },
  ],
};

/** Content hash: `SHA-256 objects`. */
export const hashIcon: CommandIconDefinition = {
  name: 'hash',
  label: 'Content hash',
  command: 'SHA-256 objects',
  elements: [
    { kind: 'path', d: 'M10 4 8 20M16 4l-2 16' },
    { kind: 'path', d: 'M5 9h15M4 15h15', action: true },
  ],
};

/** Conflict: `mysync conflicts`. */
export const conflictIcon: CommandIconDefinition = {
  name: 'conflict',
  label: 'Conflict',
  command: 'mysync conflicts',
  conflict: true,
  elements: [
    { kind: 'path', d: 'M3 12h7M7.5 9l3 3-3 3M21 12h-7M16.5 9l-3 3 3 3M12 4.5v2.5M12 17v2.5' },
  ],
};

/** Diff: `mysync diff`. */
export const diffIcon: CommandIconDefinition = {
  name: 'diff',
  label: 'Diff',
  command: 'mysync diff',
  elements: [
    { kind: 'path', d: 'M5 4h14a1 1 0 0 1 1 1v14a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M12 4v16' },
    { kind: 'path', d: 'M6.5 12h3M14.5 12h3M16 10.5v3', action: true },
  ],
};

/** Resolve: `mysync resolve`. */
export const resolveIcon: CommandIconDefinition = {
  name: 'resolve',
  label: 'Resolve',
  command: 'mysync resolve',
  elements: [
    { kind: 'path', d: 'M6 3v4a5 5 0 0 0 5 5h2a5 5 0 0 0 5-5V3' },
    { kind: 'path', d: 'M12 12v4' },
    { kind: 'path', d: 'M9 18.5l2 2 4-4', action: true },
  ],
};

/** Notes: `mysync notes`. */
export const notesIcon: CommandIconDefinition = {
  name: 'notes',
  label: 'Notes',
  command: 'mysync notes',
  elements: [
    { kind: 'path', d: 'M5 4h14a1 1 0 0 1 1 1v9l-6 6H5a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M14 20v-5a1 1 0 0 1 1-1h5' },
    { kind: 'path', d: 'M8 8.5h8M8 12h4', action: true },
  ],
};

/** Key/value pairs: `mysync kv`. */
export const kvIcon: CommandIconDefinition = {
  name: 'kv',
  label: 'Key/value pairs',
  command: 'mysync kv',
  elements: [
    { kind: 'circle', cx: 8, cy: 16, r: 4 },
    { kind: 'path', d: 'M10.8 13.2 19.5 4.5' },
    { kind: 'path', d: 'M15.5 8.5l2.5 2.5M17.5 6.5 20 9', action: true },
  ],
};

/** Compression: `mysync compression`. */
export const compressionIcon: CommandIconDefinition = {
  name: 'compression',
  label: 'Compression',
  command: 'mysync compression',
  elements: [
    { kind: 'path', d: 'M12 3v6M9 6l3 3 3-3M12 21v-6M9 18l3-3 3 3', action: true },
    { kind: 'path', d: 'M4 12h16' },
  ],
};

/** Update: `mysync update`. */
export const updateIcon: CommandIconDefinition = {
  name: 'update',
  label: 'Update',
  command: 'mysync update',
  elements: [
    { kind: 'circle', cx: 12, cy: 12, r: 8.5 },
    { kind: 'path', d: 'M12 16.5v-9M8.5 11 12 7.5l3.5 3.5', action: true },
  ],
};

/** Self-check / signed: `mysync self-check`. */
export const selfCheckIcon: CommandIconDefinition = {
  name: 'self-check',
  label: 'Self-check / signed',
  command: 'mysync self-check',
  elements: [
    { kind: 'path', d: 'M12 3l7 3v5c0 4.5-3 8-7 10-4-2-7-5.5-7-10V6z' },
    { kind: 'path', d: 'M9 12l2 2 4-4', action: true },
  ],
};

/** Machine: `local / remote`. */
export const machineIcon: CommandIconDefinition = {
  name: 'machine',
  label: 'Machine',
  command: 'local / remote',
  elements: [
    { kind: 'path', d: 'M5 5h14a1 1 0 0 1 1 1v9H4V6a1 1 0 0 1 1-1z' },
    { kind: 'path', d: 'M2.5 18.5h19' },
    { kind: 'path', d: 'M10 10h4', action: true },
  ],
};

/** Every command icon, in the order of the iconography sheet (for galleries and pickers). */
export const commandIcons: readonly CommandIconDefinition[] = [initIcon, syncIcon, cloneIcon, pushIcon, storageIcon, hashIcon, conflictIcon, diffIcon, resolveIcon, notesIcon, kvIcon, compressionIcon, updateIcon, selfCheckIcon, machineIcon];
