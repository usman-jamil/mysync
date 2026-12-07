// The JSON `mysync web` sends and accepts (libs/mysync/local-site-host/Json/Dtos.cs, camelCase).
// Keep the two in step: a renamed field there is a blank on this page.

export type FileStatus =
  | 'synced'
  | 'new-here'
  | 'changed-here'
  | 'deleted-here'
  | 'new-in-share'
  | 'changed-in-share'
  | 'deleted-in-share'
  | 'conflict'
  | 'ignored'
  | 'skipped';

export type JobKind = 'rescan' | 'sync' | 'resolve' | 'push' | 'publish' | 'unpublish';
export type Direction = 'upload' | 'download';

export interface ErrorDto {
  code: string;
  description: string;
  type: 'validation' | 'problem' | 'not-found' | 'conflict' | 'failure';
}

export interface StorageDto {
  provider: string;
  account: string;
  container: string;
}

export interface CountDto {
  files: number;
  bytes: number;
}

export interface TransferDto {
  files: number;
  bytes: number;
  storedBytes: number;
}

export interface EntryDto {
  path: string;
  isFolder: boolean;
  status: FileStatus;
  size: number | null;
  mtimeUtc: string | null;
  changedBy: string | null;
  changedAt: number | null;
  conflictKind: string | null;
  detail: string | null;
  /** A conflict `resolve` can decide (a sync recorded it). */
  recorded: boolean;
  inShare: boolean;
  onDisk: boolean;
}

export interface StatusDto {
  shareId: string;
  names: string[];
  storage: StorageDto;
  rootPath: string;
  headRevision: number;
  headUpdatedBy: string | null;
  headUpdatedUtc: string | null;
  compression: string;
  shareEntryCount: number;
  toUpload: CountDto;
  toDownload: CountDto;
  toDelete: number;
  conflicts: number;
  skipped: number;
  pendingChanges: number;
  noteCount: number | null;
  newestNoteUtc: string | null;
  warnings: string[];
  conflictDetails: ConflictDetailDto[];
  entries: EntryDto[];
}

export interface ConflictSideDto {
  type: 'file' | 'dir';
  size: number | null;
  mtimeUtc: string | null;
}

/** Both sides of an open conflict; a `null` side deleted it. */
export interface ConflictDetailDto {
  path: string;
  kind: string;
  local: ConflictSideDto | null;
  remote: ConflictSideDto | null;
  remoteRevision: number;
  remoteUpdatedBy: string;
}

export interface JobDto {
  kind: JobKind;
  name: string;
  pushPath: string | null;
  pushShare: string | null;
  publishId: string | null;
}

export interface SkippedDto {
  path: string;
  cause: string;
  detail: string;
}

export interface SyncResultDto {
  revision: number;
  committed: boolean;
  uploaded: TransferDto;
  downloaded: TransferDto;
  deletedLocally: number;
  deletedRemotely: number;
  conflicts: { path: string; kind: string }[];
  skipped: SkippedDto[];
  warnings: string[];
  resolved: string[];
}

export interface PushResultDto {
  shareId: string | null;
  shareName: string | null;
  target: string;
  revision: number | null;
  committed: boolean;
  created: boolean;
  files: number;
  bytes: number;
  uploaded: TransferDto;
  alreadyStored: TransferDto;
  skipped: SkippedDto[];
  warnings: string[];
  pullCommand: string | null;
  deleteCommand: string | null;
}

export interface PublishResultDto {
  publishId: string;
  url: string;
  folderUrl: string;
  revision: number;
  title: string;
  files: number;
  bytes: number;
  verified: boolean;
  verificationDetail: string | null;
  shellCommand: string;
  powerShellCommand: string;
  skipped: { path: string; reason: string }[];
  warnings: string[];
}

export interface UnpublishResultDto {
  publishId: string;
  url: string;
  blobsDeleted: number;
}

export interface JobResultDto {
  status: StatusDto | null;
  sync: SyncResultDto | null;
  push: PushResultDto | null;
  publish: PublishResultDto | null;
  unpublish: UnpublishResultDto | null;
}

export interface DirectionDto {
  files: number;
  bytes: number;
  filesDone: number;
  bytesDone: number;
  rate: number;
  current: string | null;
}

export interface RunningDto {
  job: JobDto;
  phase: string | null;
  upload: DirectionDto | null;
  download: DirectionDto | null;
  finished: string[];
  cancelling: boolean;
}

export interface OutcomeDto {
  job: JobDto;
  outcome: 'finished' | 'failed' | 'cancelled';
  result: JobResultDto | null;
  error: ErrorDto | null;
  time: string;
}

export interface ActivityDto {
  time: string;
  kind: string;
  text: string;
  tone: 'ok' | 'error' | 'muted' | string;
}

export interface ShareInfoDto {
  shareId: string | null;
  shareName: string | null;
  folderPath: string;
  mysyncVersion: string;
}

export interface StateDto {
  share: ShareInfoDto;
  status: StatusDto | null;
  problem: ErrorDto | null;
  running: RunningDto | null;
  last: OutcomeDto | null;
  activity: ActivityDto[];
}

export interface JobEventDto {
  event: 'started' | 'finished' | 'failed' | 'cancelled';
  job: JobDto;
  result: JobResultDto | null;
  error: ErrorDto | null;
}

export interface PublicationDto {
  id: string;
  status: 'pending' | 'published' | 'failed';
  title: string;
  revision: number;
  files: number;
  bytes: number;
  createdUtc: string;
  createdBy: string;
  publishAccount: string;
  url: string;
  folderUrl: string | null;
  shellCommand: string | null;
  powerShellCommand: string | null;
}

export interface PublicationListDto {
  shareId: string;
  publications: PublicationDto[];
}

export interface NoteDto {
  id: string;
  shortId: string;
  createdUtc: string;
  author: string;
  revision: number;
  text: string;
}

export interface NoteListDto {
  shareId: string;
  shareName: string | null;
  total: number;
  notes: NoteDto[];
  warnings: ErrorDto[];
}

export interface NoteAddedDto {
  shareId: string;
  shareName: string | null;
  note: NoteDto;
}

export interface DiffSideDto {
  type: string;
  sha256: string | null;
  size: number | null;
  mtimeUtc: string | null;
  executable: boolean;
  revision: number | null;
  updatedBy: string | null;
}

export interface DiffLineDto {
  /** `+` added, `-` removed, a space for context. */
  op: string;
  text: string;
}

export interface DiffSectionDto {
  title: string;
  oldLabel: string;
  newLabel: string;
  outcome: string;
  added: number;
  removed: number;
  hunks: { header: string; lines: DiffLineDto[] }[];
  description: string | null;
}

export interface PathDiffDto {
  path: string;
  kind: string | null;
  local: DiffSideDto | null;
  remote: DiffSideDto | null;
  base: DiffSideDto | null;
  sections: DiffSectionDto[];
  notes: string[];
}

export interface DiffDto {
  shareId: string;
  items: PathDiffDto[];
}
