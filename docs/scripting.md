[mysync](../README.md) › [Contents](../README.md#contents) › Scripting: `--json` and exit codes

# Scripting: `--json` and exit codes

With `--json`, every command prints exactly one JSON document on stdout, even when it fails, and that document ends with `exitCode`. Progress, warnings and errors always go to stderr. When output isn't a terminal it is plain text: no colours, escape codes or line wrapping.

| Exit code | Meaning |
| --- | --- |
| 0 | Success |
| 1 | Unexpected error (details with `--verbose`) |
| 2 | Usage or configuration error (bad option, a removed form such as `sync <share>` or `sync --name`, `init` in a folder whose name makes no share name and no `--name`, missing or invalid environment variable, no AWS credentials, the wrong region for the bucket, this machine's clock too far off, `resolve` on a path not in conflict, a note or value that's empty, too long or not UTF-8 text, a note ID prefix that matches several notes, a key that isn't one, the publishing account's static website is off, the S3 publishing bucket not public or publicly listable, `push --stdin` with a terminal instead of a pipe, given twice, or with a name that can't be a file of the push folder or that a pushed path already takes) |
| 3 | Finished, but conflicts are open (takes precedence over 9) |
| 4 | Folder precondition failed: not empty, already a share, not a share, or an unsafe root; the name is taken; `kv set` of a key that differs from an existing one only by case; `update` can't replace this binary; `push` from a folder that already syncs with that share, or the share has a file where the host's folder would go; `pull` into a folder that syncs with that share, or local files in the way; `clone` into a file, into a folder inside a share, or a folder that can't be created; `push --stdin` couldn't keep standard input in the temp folder (full disk), with nothing committed |
| 5 | Another machine kept committing; try again |
| 6 | Another mysync is working in this folder (or a `mysync tui` or `mysync web` is open there) |
| 7 | The mass-delete safety check stopped the sync |
| 8 | Share not found, deleted, never finished, or no share has that name; the storage rejected the credentials (or an AWS session expired); no such release or publication; or a stored file uses an encoding this mysync can't read (upgrade mysync); `pull --latest` in a share with no pushed folders; no such note or key |
| 9 | Finished, but some paths were skipped (busy, unreadable, invalid name) |
| 10 | Published, but the publication couldn't be opened from the internet (check `MYSYNC_PUBLISH_BASE_URL`) |
| 130 | Cancelled (Ctrl+C) |

`push --json` has `stdin`: `{ "name": "run.log", "bytes": 18432 }` when `--stdin` was used (the name in the push folder and the number of bytes read), else `null`.

---

← [Publishing a share](publishing.md) · [Contents](../README.md#contents) · [What mysync keeps in the folder](folder-state.md) →
